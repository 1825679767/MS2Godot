using System.Numerics;

namespace Ms2.Ui.Hud;

/// <summary>
/// UIUGCCubeNoticePopup (uiugccubenoticepopup.cpp, "UGCCubeNoticePopup", movie uiugccubenoticepopup, LoadSwf(7)): the sign
/// over a notice cube (function cube kind 0xc). FUN_1412273b0 (functioncubeobject.cpp:850-875) makes it on the first show with
/// its point at the cube 150 up (SetPtWorld) and the cube's text (SetText(m_notice.m_strType, text)), then StartShowing;
/// every show then sets the text again and SetVisible(1). HideNotice is SetVisible(0).
/// <para>StartShowing sets the pending hide and the shown flag; each frame (vfunc_15, with a local player) a pending hide hides
/// the movie (vfunc_52), then a shown popup places itself (UpdateScreenPosition, only while m_bVisible), else the movie is
/// hidden. SetVisible(b) does nothing before the movie loaded or when b is unchanged; else a show pushes setText(title,
/// text), then setShow(b). OnLoadComplete is SetVisible(1).</para>
/// </summary>
public sealed class CubeNoticePopup
{
    /// <summary>SetPtWorld: the cube's position, 150 up.</summary>
    public Vector3 Point { get; init; }
    /// <summary>SetText: the cube's notice type string (the movie's title) and its text.</summary>
    public string Title { get; private set; } = "";
    public string Text { get; private set; } = "";
    /// <summary>StartShowing's shown flag.</summary>
    public bool Shown { get; private set; }
    /// <summary>StartShowing's pending hide (vfunc_52 at the next frame).</summary>
    public bool HidePending { get; private set; }
    /// <summary>m_bVisible (SetVisible).</summary>
    public bool On { get; private set; }
    /// <summary>The movie finished loading.</summary>
    public bool Loaded { get; private set; }
    /// <summary>The movie's visibility (vfunc_8).</summary>
    public bool Visible { get; private set; }
    /// <summary>The movie's position, set by <see cref="Frame"/>.</summary>
    public Vector2 Position { get; private set; }
    public bool Closed { get; private set; }

    /// <summary>The movie's root calls: setText(title, text), then setShow(bool).</summary>
    public Action<string, string> SetTextCall;
    public Action<bool> SetShowCall;
    /// <summary>The movie's vfunc_8: the root entity's visibility, called when <see cref="Visible"/> changes.</summary>
    public Action<bool> SetVisibleCall;

    public void SetText(string title, string text) { Title = title ?? ""; Text = text ?? ""; }

    public void StartShowing() { HidePending = true; Shown = true; }

    /// <summary>StopShowing: the entity goes.</summary>
    public void Close() { Closed = true; HidePending = false; Shown = false; }

    /// <summary>OnLoadComplete: the base, then SetVisible(1).</summary>
    public void OnLoaded()
    {
        Loaded = true;
        SetVisible(true);
    }

    /// <summary>SetVisible: nothing before the load or when unchanged; a show pushes setText first, then setShow.</summary>
    public void SetVisible(bool on)
    {
        if (!Loaded || On == on) return;
        On = on;
        if (on) SetTextCall?.Invoke(Title, Text);
        SetShowCall?.Invoke(on);
    }

    /// <summary>
    /// vfunc_15 and UpdateScreenPosition: with a local player, a pending hide hides the movie; a shown popup that is visible
    /// (m_bVisible) is placed where <paramref name="project"/> puts its point, times the movie scale, centred (the width
    /// halved in integers) and 15 above its height, and shown; off the screen it is hidden. A shown popup that is not visible
    /// keeps its movie as it is; one not shown is hidden.
    /// </summary>
    public void Frame(bool hasLocalPlayer, Func<Vector3, Vector2?> project, float movieScale, int width, int height)
    {
        if (Closed || !hasLocalPlayer) return;
        if (HidePending) { ShowMovie(false); HidePending = false; }
        if (!Shown) { ShowMovie(false); return; }
        if (!On) return;
        if (project(Point) is not { } s) { ShowMovie(false); return; }
        ShowMovie(true);
        s *= movieScale;
        Position = new Vector2(s.X - (float)(width / 2), s.Y - height - 15f);
    }

    void ShowMovie(bool on)
    {
        if (Visible == on) return;
        Visible = on;
        SetVisibleCall?.Invoke(on);
    }
}

/// <summary>
/// The notice cubes' popups and CubeMapInformationService::FUN_1410c8e40 (cubemapinformationservice_3.cpp:3767-3806), run each
/// frame with a local player: the kind 0xc function cubes within <see cref="SearchRange"/> of the pc (FUN_1412314e0,
/// functioncubeobject.cpp:2757) whose state is 1, whose placed cube has a notice, and that are within 150 × (type − 0.5) of
/// the pc. Cubes of the last set (f498) no longer found are hidden (HideNotice); new ones are shown (FUN_1412273b0); the set
/// becomes the found ones. A notice set by OnHomeAction 12/0 hides the cube's popup and drops it from the set
/// (RemoveFunctionCubeObject), so the next frame shows the new text.
/// </summary>
public sealed class CubeNotices : IDisposable
{
    /// <summary>FUN_1412314e0's range around the pc.</summary>
    public const float SearchRange = 600f;
    /// <summary>The show radius per notice type step.</summary>
    public const float RadiusStep = 150f;
    /// <summary>ControlType of a notice cube.</summary>
    public const int NoticeKind = 0xc;

    readonly CubeCellMap map;
    readonly Dictionary<int, FunctionCubes.Cube> noticeCubes = new();
    readonly Dictionary<int, CubeNoticePopup> popups = new();
    HashSet<int> shown = new(), found = new();

    /// <summary>A popup was made (first show) or closed (its cube left); the host makes or drops its movie.</summary>
    public Action<int, CubeNoticePopup> Opened, Closed;

    public CubeNotices(CubeCellMap map)
    {
        this.map = map;
        map.Functions.Added += OnAdded;
        map.Functions.Removed += OnRemoved;
        map.NoticeSet += OnNoticeSet;
        foreach (var c in map.Functions.All) OnAdded(c);
    }

    public void Dispose()
    {
        map.Functions.Added -= OnAdded;
        map.Functions.Removed -= OnRemoved;
        map.NoticeSet -= OnNoticeSet;
    }

    public int Count => popups.Count;
    public CubeNoticePopup Of(int cellKey) => popups.TryGetValue(cellKey, out var p) ? p : null;
    public bool IsShown(int cellKey) => shown.Contains(cellKey);

    void OnAdded(FunctionCubes.Cube c)
    {
        if (c.Kind == NoticeKind) noticeCubes[c.CellKey] = c;
    }

    void OnRemoved(FunctionCubes.Cube c)
    {
        if (c.Kind != NoticeKind) return;
        if (noticeCubes.TryGetValue(c.CellKey, out var had) && had == c) noticeCubes.Remove(c.CellKey);
        shown.Remove(c.CellKey);
        if (!popups.Remove(c.CellKey, out var p)) return;
        p.Close();
        Closed?.Invoke(c.CellKey, p);
    }

    /// <summary>RemoveFunctionCubeObject (:1633): the key's popup is hidden and it leaves the shown set.</summary>
    void OnNoticeSet(int cellKey)
    {
        if (!shown.Remove(cellKey)) return;
        Hide(cellKey);
    }

    void Hide(int cellKey)
    {
        if (popups.TryGetValue(cellKey, out var p)) p.SetVisible(false);
    }

    /// <summary>FUN_1412273b0: a kind 0xc cube with a non-empty text makes its popup on the first show, then sets the text and shows it.</summary>
    void Show(FunctionCubes.Cube c, CubeNotice notice)
    {
        if (c.Kind != NoticeKind || string.IsNullOrEmpty(notice.Text)) return;
        string title = c.Data?.NoticeType ?? "";
        if (!popups.TryGetValue(c.CellKey, out var p))
        {
            p = new CubeNoticePopup { Point = c.Position + new Vector3(0, 0, 150f) };
            p.SetText(title, notice.Text);
            popups[c.CellKey] = p;
            Opened?.Invoke(c.CellKey, p);
            p.StartShowing();
        }
        p.SetText(title, notice.Text);
        p.SetVisible(true);
    }

    /// <summary>FUN_1410c8e40 for the pc at <paramref name="pc"/> (null: no local player, nothing runs).</summary>
    public void Tick(Vector3? pc)
    {
        if (pc is not { } at || noticeCubes.Count == 0 && shown.Count == 0) return;
        found.Clear();
        float range2 = SearchRange * SearchRange;
        foreach (var (key, c) in noticeCubes)
        {
            if (Vector3.DistanceSquared(c.Position, at) > range2) continue;
            if (c.State != 1) continue;
            if (map.NoticeOf(key) is not { } n) continue;
            float r = RadiusStep * (n.Type - 0.5f);
            if (r < 0 || Vector3.Distance(at, c.Position) > r) continue;
            found.Add(key);
        }
        foreach (int key in shown)
            if (!found.Contains(key)) Hide(key);
        foreach (int key in found)
            if (!shown.Contains(key) && noticeCubes.TryGetValue(key, out var c) && map.NoticeOf(key) is { } n) Show(c, n);
        (shown, found) = (found, shown);
    }
}
