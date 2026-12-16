using System.Globalization;
using System.Numerics;
using Ms2.Avm2.Flash;
using Ms2.Formats.World;

namespace Ms2.Ui.Hud;

/// <summary>
/// Per-frame world-to-screen projection delegate without nullable or heap allocation.
/// Returns true and writes screen pixel coordinates when the point is in front of the camera.
/// </summary>
public delegate bool CubeUgcHeadProject(Vector3 worldMs2, out float screenX, out float screenY);

/// <summary>
/// Logic of one <c>UICubeUGCHead</c> (uicubeugchead.cpp:34-184, UI id 0x4e63, movie <c>uicubeugchead</c>, layer 2):
/// floats a UGC cube's item name and <c>ID:{cellKey}</c> over its cell while the trigger editor (dialog 0x4e6b) is open.
/// Per-frame placement (<see cref="Frame"/>) mutates fields in place and allocates 0 bytes.
/// </summary>
public sealed class CubeUgcHead
{
    public const int UiId = 0x4e63;
    /// <summary>vfunc_52 (@0x1419067d0, uicubeugchead.cpp:122): setFontSize(0x12).</summary>
    public const int FontSize = 0x12;
    /// <summary>vfunc_52 (:123-126): green (0x45ff98) for TriggerTool cubes (FUN_140707660), cyan (0x3df0fb) for trigger-controlled cubes.</summary>
    public const int TriggerToolColor = 0x45ff98;
    public const int TriggerControlColor = 0x3df0fb;

    public int CellKey { get; }
    public Vector3 WorldPosition { get; }
    public string CubeName { get; }
    public string IdText { get; private set; }
    public int ObjectCode { get; }
    /// <summary>FUN_140707660(objCode) != 0 (objectdata.cpp:505: UseUiFunction == 1).</summary>
    public bool IsTriggerTool { get; }
    /// <summary>IsTriggerControlEnabled(objCode) != 0 (objectdata.cpp:523: EnableTriggerControl != 0).</summary>
    public bool IsTriggerControl { get; }

    /// <summary>m_80 (IsShown, uicubeugchead.cpp:51).</summary>
    public bool Shown { get; private set; }
    /// <summary>m_84 (dirty flag flushed by vfunc_52, :57, :108).</summary>
    public bool Dirty { get; private set; }
    /// <summary>Current screen visibility (vfunc_8).</summary>
    public bool Visible { get; private set; }
    /// <summary>Current scaled screen position (SetPositionFloat, :173).</summary>
    public float ScreenX { get; private set; }
    public float ScreenY { get; private set; }

    public int FontColor => IsTriggerTool ? TriggerToolColor : TriggerControlColor;

    public CubeUgcHead(int cellKey, Vector3 worldPosition, string cubeName, int objCode, bool isTriggerTool, bool isTriggerControl)
    {
        CellKey = cellKey;
        WorldPosition = worldPosition;
        CubeName = cubeName ?? "";
        ObjectCode = objCode;
        IsTriggerTool = isTriggerTool;
        IsTriggerControl = isTriggerControl;
        IdText = FormatId(cellKey);
    }

    static string FormatId(int id) => string.Create(CultureInfo.InvariantCulture, $"ID:{id}");

    /// <summary>UICubeUGCHead::Show (@0x141906610, uicubeugchead.cpp:57): sets id, marks dirty and shown.</summary>
    public void Show(int id)
    {
        if (id != CellKey || string.IsNullOrEmpty(IdText)) IdText = FormatId(id);
        Dirty = true;
        Shown = true;
    }

    /// <summary>UICubeUGCHead::FUN_141906650 (@0x141906650, uicubeugchead.cpp:65): clears dirty and shown.</summary>
    public void Hide()
    {
        Dirty = false;
        Shown = false;
        Visible = false;
    }

    /// <summary>UICubeUGCHead::CanShowLabel (@0x1419066c0, uicubeugchead.cpp:79-89).</summary>
    public bool CanShowLabel(bool triggerEditorOpen, bool debugUi = false)
    {
        if (IsTriggerTool || IsTriggerControl)
        {
            if (triggerEditorOpen) return true;
        }
        return debugUi;
    }

    /// <summary>Marks initial data as applied (end of vfunc_52, :128).</summary>
    public void MarkClean() => Dirty = false;

    /// <summary>
    /// UICubeUGCHead::vfunc_15 + UpdateScreenPosition (@0x141906a80, @0x141906b60, uicubeugchead.cpp:133-180).
    /// Zero allocations per frame.
    /// </summary>
    public void Frame(bool triggerEditorOpen, bool debugUi, CubeUgcHeadProject project, float movieScale)
    {
        if (!Shown)
        {
            Visible = false;
            return;
        }
        bool allowed = CanShowLabel(triggerEditorOpen, debugUi);
        if (!allowed || project == null)
        {
            Visible = false;
            return;
        }
        if (project(WorldPosition, out float sx, out float sy))
        {
            Visible = true;
            ScreenX = sx * movieScale;
            ScreenY = sy * movieScale;
        }
        else
        {
            Visible = false;
        }
    }
}

/// <summary>
/// Movie controller for one <see cref="CubeUgcHead"/> (<c>uicubeugchead</c>, UI id 0x4e63, layer 2,
/// uicubeugchead.cpp:34-184). Uses direct <see cref="AsDisplayObject"/> property writes in <see cref="SyncFrame"/>
/// so per-frame placement allocates 0 bytes.
/// </summary>
public sealed class CubeUgcHeadController : UiController
{
    public override string Movie => "uicubeugchead";
    public override bool FullViewportOverlay => true;
    protected override string EntityMethod => "setData";
    protected override bool IsDialog => false;
    public override int LoadLayer => CommonDepth.NameTag;   // LoadSwf(2, 1, 0)
    public override bool VisibleOnLoad => false;            // m_58 = 0
    public override string TypeName => "CubeUGCHead";

    public CubeUgcHead Head { get; }

    AsDisplayObject cachedDisplay;
    bool? placedVisible;
    float placedX = float.NaN, placedY = float.NaN;

    public CubeUgcHeadController(CubeUgcHead head) => Head = head;

    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        cachedDisplay = Host?.Entity as AsDisplayObject;
    }

    /// <summary>vfunc_52 (@0x1419067d0, uicubeugchead.cpp:108-131): writes alpha, name, ID, font size, and font color.</summary>
    public void ApplyData(bool triggerEditorOpen, bool debugUi = false)
    {
        if (Host?.Entity == null) return;
        bool show = Head.CanShowLabel(triggerEditorOpen, debugUi);
        ApplyEntityVisible(show);
        if (cachedDisplay != null) cachedDisplay.alpha = 1.0;
        else Host.Set(Host.Entity, "alpha", 1.0);
        Host.Invoke(Host.Entity, "setData", Head.CubeName, Head.IdText);
        Host.Invoke(Host.Entity, "setFontSize", (double)CubeUgcHead.FontSize);
        Host.Invoke(Host.Entity, "setFontColor", (double)Head.FontColor);
        Head.MarkClean();
    }

    /// <summary>Per-frame placement without allocation: flushes dirty data once, then updates AsDisplayObject x/y/visible directly.</summary>
    public void SyncFrame(bool triggerEditorOpen, bool debugUi, CubeUgcHeadProject project, float movieScale)
    {
        if (Host?.Entity == null) return;
        if (Head.Dirty) ApplyData(triggerEditorOpen, debugUi);
        Head.Frame(triggerEditorOpen, debugUi, project, movieScale);
        ApplyEntityVisible(Head.Visible);
        if (Head.Visible) Place(Head.ScreenX, Head.ScreenY);
    }

    void ApplyEntityVisible(bool visible)
    {
        if (placedVisible == visible) return;
        placedVisible = visible;
        if (cachedDisplay != null) cachedDisplay.visible = visible;
        else Host.Set(Host.Entity, "visible", visible);
    }

    /// <summary>SetPositionFloat (@0x141906b60, :173): zero-alloc when entity is a DisplayObject.</summary>
    public void Place(float x, float y)
    {
        if (x == placedX && y == placedY) return;
        placedX = x;
        placedY = y;
        if (cachedDisplay != null)
        {
            cachedDisplay.x = x;
            cachedDisplay.y = y;
        }
        else
        {
            Host.Set(Host.Entity, "x", (double)x);
            Host.Set(Host.Entity, "y", (double)y);
        }
    }
}

/// <summary>
/// CubeMapInformationService's <c>f228</c> map of <see cref="CubeUgcHead"/> labels (cubemapinformationservice_3.cpp:1028,
/// 4886-4892, 5193-5195, 5532-5534): tracks placed function cubes eligible for trigger labels
/// (<c>FUN_140707660</c> TriggerTool or <c>IsTriggerControlEnabled</c>) and keeps a flat list for zero-alloc iteration.
/// </summary>
public sealed class CubeUgcHeads : IDisposable
{
    readonly CubeCellMap map;
    readonly Func<int, string> itemName;
    readonly Func<int, ObjectData> objectData;
    readonly Dictionary<int, CubeUgcHead> byKey = new();
    readonly List<CubeUgcHead> list = new();

    public Action<int, CubeUgcHead> Added;
    public Action<int, CubeUgcHead> Removed;

    public CubeUgcHeads(CubeCellMap map, Func<int, string> itemName, Func<int, ObjectData> objectData)
    {
        this.map = map;
        this.itemName = itemName;
        this.objectData = objectData;
        map.Functions.Added += OnCubeAdded;
        map.Functions.Removed += OnCubeRemoved;
        foreach (var c in map.Functions.All) OnCubeAdded(c);
    }

    public void Dispose()
    {
        map.Functions.Added -= OnCubeAdded;
        map.Functions.Removed -= OnCubeRemoved;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var h = list[i];
            h.Hide();
            Removed?.Invoke(h.CellKey, h);
        }
        list.Clear();
        byKey.Clear();
    }

    public int Count => list.Count;
    public IReadOnlyList<CubeUgcHead> All => list;
    public CubeUgcHead Find(int cellKey) => byKey.TryGetValue(cellKey, out var h) ? h : null;

    void OnCubeAdded(FunctionCubes.Cube c)
    {
        if (c == null) return;
        var cube = c.Data ?? objectData?.Invoke(c.ObjectId)?.Cube;
        if (cube is not { Enabled: true }) return;
        bool triggerTool = cube.UiFunction == 1;                 // FUN_140707660 (objectdata.cpp:505)
        bool triggerControl = cube.EnableTriggerControl != 0;    // IsTriggerControlEnabled (objectdata.cpp:523)
        if (!triggerTool && !triggerControl) return;
        if (byKey.TryGetValue(c.CellKey, out var old))
        {
            old.Hide();
            list.Remove(old);
            byKey.Remove(c.CellKey);
            Removed?.Invoke(c.CellKey, old);
        }
        var (cx, cy, cz) = CubeCell.Unpack(c.CellKey);
        var world = new Vector3(cx * CubeCell.Size, cy * CubeCell.Size, cz * CubeCell.Size);
        string name = itemName?.Invoke(c.ItemId) ?? "";
        var head = new CubeUgcHead(c.CellKey, world, name, c.ObjectId, triggerTool, triggerControl);
        head.Show(c.CellKey);
        byKey[c.CellKey] = head;
        list.Add(head);
        Added?.Invoke(c.CellKey, head);
    }

    void OnCubeRemoved(FunctionCubes.Cube c)
    {
        if (c == null || !byKey.Remove(c.CellKey, out var head)) return;
        head.Hide();
        list.Remove(head);
        Removed?.Invoke(c.CellKey, head);
    }

    /// <summary>Updates all heads in place with zero heap allocation per frame.</summary>
    public void TickAll(bool triggerEditorOpen, bool debugUi, CubeUgcHeadProject project, float movieScale)
    {
        for (int i = 0; i < list.Count; i++)
            list[i].Frame(triggerEditorOpen, debugUi, project, movieScale);
    }
}
