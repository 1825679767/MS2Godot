using System;
using Ms2.Avm2;
using Ms2.Avm2.Flash;

namespace Ms2.Ui.Hud;

/// <summary>
/// Opt-in QoL wheel-zoom mode for the minimap: replaces <c>MinimapDialog.onMouseWheel</c> on <c>m_maxpanel</c> (which
/// resizes the frame in 4 coarse steps in the retail movie) with fine 0.25-step map zoom across [0.5, 2.0] via
/// <c>m_maxpanel.changeFieldScale(zoom, fullmap)</c>, matching <c>m_controller.m_zoomin</c> / <c>m_zoomout</c> to the same
/// 0.25 step while keeping <c>Shift+Wheel</c> (and the corner resize handle) for resizing the frame.
/// Default is off (<see cref="WheelZoom"/> = false) so retail wheel-resize behaviour is preserved unless opted in.
/// </summary>
public sealed partial class MinimapController
{
    /// <summary>Fine zoom range and step when <see cref="WheelZoom"/> is enabled (0.5 = full-map fit; 0.75..2.0 = player-centred).</summary>
    public const double MinZoom = 0.5, MaxZoom = 2.0, ZoomStep = 0.25;

    bool wheelZoom;
    bool wheelZoomAttached;
    object wheelZoomEntity;
    Name movieWheelName, movieZoomInName, movieZoomOutName;
    bool hasMovieWheel, hasMovieZoomIn, hasMovieZoomOut;
    AsFunction wheelZoomHandler, zoomInHandler, zoomOutHandler;

    /// <summary>Opt-in QoL: when true, mouse wheel over the minimap zooms the map in 0.25 increments [0.5..2.0]
    /// (Shift+Wheel still resizes the frame) and +/- zoom buttons use 0.25 increments. Default false matches retail.</summary>
    public bool WheelZoom
    {
        get => wheelZoom;
        set
        {
            if (wheelZoom == value) return;
            wheelZoom = value;
            if (uiInitialized && Host?.Entity != null) SyncWheelZoomListeners();
        }
    }

    /// <summary>The minimap's current zoom level as reported by <c>m_maxpanel.getZoom()</c> (0.5 in full-map mode).</summary>
    public double CurrentZoom =>
        Host?.Entity != null && maxPanel != null ? Num(Host.Invoke(maxPanel, "getZoom")) : SavedScale;

    /// <summary>Steps <paramref name="current"/> by one <see cref="ZoomStep"/> (0.25) in the sign of <paramref name="delta"/>,
    /// snapped to the 0.25 grid and clamped to [<see cref="MinZoom"/>, <see cref="MaxZoom"/>].</summary>
    public static double StepZoom(double current, int delta)
    {
        if (double.IsNaN(current) || double.IsInfinity(current)) current = 1.0;
        double snapped = Math.Round(Math.Clamp(current, MinZoom, MaxZoom) / ZoomStep) * ZoomStep;
        if (delta == 0) return snapped;
        return Math.Clamp(snapped + Math.Sign(delta) * ZoomStep, MinZoom, MaxZoom);
    }

    /// <summary>True when <paramref name="zoom"/> corresponds to full-map mode (the minimum zoom stop, 0.5).</summary>
    public static bool IsFullMapZoom(double zoom) => zoom <= MinZoom + 1e-4;

    /// <summary>Steps the minimap zoom in (+1) or out (-1) by 0.25 when the movie is loaded and not showing the Tab large map.</summary>
    public void StepZoomBy(int dir)
    {
        if (Host?.Entity == null || maxPanel == null || dir == 0) return;
        if (Rt.ToBoolean(Host.Invoke("isUsingTab"))) return;
        double cur = CurrentZoom;
        double next = StepZoom(cur, dir);
        bool nextFull = IsFullMapZoom(next);
        if (Math.Abs(next - cur) < 1e-4 && nextFull == FullMap) return;
        ApplyFineZoom(next, nextFull, notifySave: true);
    }

    /// <summary>Applies an arbitrary zoom in [<see cref="MinZoom"/>, <see cref="MaxZoom"/>] directly to
    /// <c>m_maxpanel.changeFieldScale</c> without <c>MinimapDialog.setScale</c>'s 3-stop (0.5/1.0/1.5) quantization.</summary>
    void ApplyFineZoom(double zoom, bool fullMap, bool notifySave)
    {
        if (Host?.Entity == null || maxPanel == null) return;
        zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        if (fullMap || IsFullMapZoom(zoom)) { zoom = MinZoom; fullMap = true; }
        if (Host.Get(Host.Entity, "m_controller") is AsObject ctrl)
        {
            if (Host.Get(ctrl, "m_zoomout") is AsObject zout) Host.Set(zout, "enabled", !fullMap && zoom > MinZoom + 1e-4);
            if (Host.Get(ctrl, "m_zoomin") is AsObject zin) Host.Set(zin, "enabled", zoom < MaxZoom - 1e-4);
        }
        FullMap = fullMap;
        SavedScale = (float)zoom;
        Host.Invoke(maxPanel, "changeFieldScale", zoom, fullMap);
        overlapInvalid = true;
        if (fieldLoaded) RefreshLocalPlayer();
        if (notifySave && RememberState && !initializingUi) saveDirty = true;
    }

    /// <summary>Called after <c>initData</c> in <see cref="BuildUIData"/>: attaches wheel-zoom listeners if enabled and
    /// restores a saved non-retail zoom (e.g. 0.75/1.25/1.75/2.0) that <c>initData</c>'s <c>setScale</c> quantized.</summary>
    void AttachWheelZoomAfterInit(float restoredScale, bool restoredFullMap)
    {
        wheelZoomAttached = false;
        wheelZoomEntity = null;
        if (!wheelZoom) return;
        SyncWheelZoomListeners();
        if (RememberState && (Math.Abs(restoredScale - CurrentZoom) > 1e-3 || restoredFullMap != FullMap))
            ApplyFineZoom(restoredScale, restoredFullMap, notifySave: false);
    }

    static bool MethodName(AsObject o, string local, out Name name)
    {
        name = default;
        if (o?.Class?.InstanceTraits == null) return false;
        foreach (var b in o.Class.InstanceTraits.All)
            if (b.Local == local && b.Kind == BindingKind.Method)
            {
                name = new Name(local, new[] { b.Ns });
                return true;
            }
        return false;
    }

    AsFunction BoundMethod(bool has, Name name) =>
        has && Host?.Entity != null ? Host.RT.GetProperty(Host.Entity, name) as AsFunction : null;

    void SyncWheelZoomListeners()
    {
        if (native != null) { native.WheelZoomChanged(); return; }
        if (Host?.Entity == null || maxPanel is not AsEventDispatcher panel) return;
        if (!ReferenceEquals(wheelZoomEntity, Host.Entity))
        {
            wheelZoomAttached = false;
            wheelZoomEntity = Host.Entity;
            wheelZoomHandler = zoomInHandler = zoomOutHandler = null;
            hasMovieWheel = MethodName(Host.Entity, "onMouseWheel", out movieWheelName);
            hasMovieZoomIn = MethodName(Host.Entity, "onClickZoomIn", out movieZoomInName);
            hasMovieZoomOut = MethodName(Host.Entity, "onClickZoomOut", out movieZoomOutName);
        }
        var movieWheel = BoundMethod(hasMovieWheel, movieWheelName);
        var movieZoomIn = BoundMethod(hasMovieZoomIn, movieZoomInName);
        var movieZoomOut = BoundMethod(hasMovieZoomOut, movieZoomOutName);
        var ctrl = Host.Get(Host.Entity, "m_controller") as AsObject;
        var zoomInBtn = ctrl != null ? Host.Get(ctrl, "m_zoomin") as AsEventDispatcher : null;
        var zoomOutBtn = ctrl != null ? Host.Get(ctrl, "m_zoomout") as AsEventDispatcher : null;

        if (wheelZoom && !wheelZoomAttached)
        {
            var rt = Host.RT;
            wheelZoomHandler ??= new AsPlainFunction(rt, new NativeMethod("minimap wheel zoom", (_, a) => { OnWheelZoom(a.Length > 0 ? a[0] : null); return null; }, (_, e) => { OnWheelZoom(e); return null; }));
            zoomInHandler ??= new AsPlainFunction(rt, new NativeMethod("minimap zoom in", (_, _) => { StepZoomBy(1); return null; }, (_, _) => { StepZoomBy(1); return null; }));
            zoomOutHandler ??= new AsPlainFunction(rt, new NativeMethod("minimap zoom out", (_, _) => { StepZoomBy(-1); return null; }, (_, _) => { StepZoomBy(-1); return null; }));
            if (movieWheel != null) panel.removeEventListener("mouseWheel", movieWheel);
            panel.addEventListener("mouseWheel", wheelZoomHandler);
            if (zoomInBtn != null)
            {
                if (movieZoomIn != null) zoomInBtn.removeEventListener("click", movieZoomIn);
                zoomInBtn.addEventListener("click", zoomInHandler);
            }
            if (zoomOutBtn != null)
            {
                if (movieZoomOut != null) zoomOutBtn.removeEventListener("click", movieZoomOut);
                zoomOutBtn.addEventListener("click", zoomOutHandler);
            }
            // Allow zooming past retail's 1.5 ceiling up to 2.0 when switched on while at 1.5
            if (zoomInBtn != null) Host.Set(zoomInBtn, "enabled", CurrentZoom < MaxZoom - 1e-4);
            wheelZoomAttached = true;
        }
        else if (!wheelZoom && wheelZoomAttached)
        {
            if (wheelZoomHandler != null) panel.removeEventListener("mouseWheel", wheelZoomHandler);
            if (movieWheel != null) panel.addEventListener("mouseWheel", movieWheel);
            if (zoomInBtn != null)
            {
                if (zoomInHandler != null) zoomInBtn.removeEventListener("click", zoomInHandler);
                if (movieZoomIn != null) zoomInBtn.addEventListener("click", movieZoomIn);
            }
            if (zoomOutBtn != null)
            {
                if (zoomOutHandler != null) zoomOutBtn.removeEventListener("click", zoomOutHandler);
                if (movieZoomOut != null) zoomOutBtn.addEventListener("click", movieZoomOut);
            }
            // Clear any saved fine pre-Tab zoom and restore retail zoom stop + +/- button enabled state.
            hasPreTabZoom = false;
            if (!Rt.ToBoolean(Host.Invoke("isUsingTab")))
                Host.Invoke("setScale", Math.Clamp(CurrentZoom, 0.5, 1.5), FullMap);
            wheelZoomAttached = false;
        }
    }

    void OnWheelZoom(object ev)
    {
        if (Host?.Entity == null || maxPanel == null || ev is not AsMouseEvent me || me.delta == 0) return;
        if (Rt.ToBoolean(Host.Invoke("isUsingTab"))) return;
        if (me.shiftKey)
        {
            if (hasMovieWheel) Host.RT.CallProperty(Host.Entity, movieWheelName, new object[] { me });
            return;
        }
        StepZoomBy(me.delta > 0 ? 1 : -1);
    }
}
