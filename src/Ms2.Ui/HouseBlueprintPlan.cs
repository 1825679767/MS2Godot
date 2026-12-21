namespace Ms2.Ui;

/// <summary>A planned cell of a <see cref="HouseBlueprintPlan"/> against the house's cubes.</summary>
public enum BlueprintCellState : byte
{
    /// <summary>Nothing placed there yet: an empty cell, or the house's own map cube, which the player can replace with the
    /// planned item (the client's replace mode, <see cref="CubeCellMap.Replace"/>).</summary>
    Pending,
    /// <summary>The planned item stands there at the planned rotation.</summary>
    Built,
    /// <summary>The planned item stands there at another rotation.</summary>
    WrongRotation,
    /// <summary>Another placed item stands there.</summary>
    Occupied,
    /// <summary>The cell is outside this house's area or above its height.</summary>
    Outside,
}

/// <summary>An item the plan still needs: the cubes of it not built yet, the ones the furnishing storage holds, and the
/// rest the player has to get.</summary>
public readonly record struct BlueprintNeed(int ItemId, int Needed, int Stored)
{
    public int Missing => Math.Max(0, Needed - Stored);
}

/// <summary>
/// An imported <see cref="HouseBlueprint"/> laid over a house (our feature): each planned cube's cell in the house (the
/// area box's low corner plus the file's cell) and its state against the house's <see cref="CubeCellMap"/>. It only reads:
/// the player builds with their own items through the normal place packets, and a cell turns
/// <see cref="BlueprintCellState.Built"/> when the cube map takes the planned item there. The states follow the map's
/// changes (one cell for a place, remove or rotate; all cells for a load or an area change), never a frame tick;
/// <see cref="Changed"/> tells the drawing.
/// </summary>
public sealed class HouseBlueprintPlan
{
    public HouseBlueprint Blueprint { get; }
    readonly BlueprintCellState[] states;
    readonly int[] keys;
    readonly Dictionary<int, int> indexOfKey = new();
    CubeCellMap cells;

    /// <summary>The states changed (after a bind, a cube change on a planned cell, a load or an area rule).</summary>
    public event Action Changed;
    /// <summary>Counts every state change, for a drawing that rebuilds only on a new value.</summary>
    public int Version { get; private set; }
    public CubeCellMap Cells => cells;
    public int Count => keys.Length;

    public HouseBlueprintPlan(HouseBlueprint blueprint)
    {
        Blueprint = blueprint ?? throw new ArgumentNullException(nameof(blueprint));
        states = new BlueprintCellState[blueprint.Cubes.Count];
        keys = new int[blueprint.Cubes.Count];
        Array.Fill(states, BlueprintCellState.Outside);
    }

    public BlueprintCellState StateAt(int i) => states[i];
    /// <summary>The planned cube's cell key in the bound house (meaningless while it is <see cref="BlueprintCellState.Outside"/>).</summary>
    public int KeyAt(int i) => keys[i];
    public BlueprintCube CubeAt(int i) => Blueprint.Cubes[i];

    /// <summary>Lays the plan over <paramref name="map"/> (a house's cube map, or null to unbind) and follows its changes.</summary>
    public void Bind(CubeCellMap map)
    {
        if (ReferenceEquals(map, cells)) { Refresh(); return; }
        Unbind();
        cells = map;
        if (cells != null)
        {
            cells.Changed += OnCube;
            cells.BatchLoaded += Refresh;
            cells.AreaApplied += Refresh;
        }
        Refresh();
    }

    public void Unbind()
    {
        if (cells == null) return;
        cells.Changed -= OnCube;
        cells.BatchLoaded -= Refresh;
        cells.AreaApplied -= Refresh;
        cells = null;
    }

    /// <summary>Every cell again: its key from the area box and its state.</summary>
    public void Refresh()
    {
        indexOfKey.Clear();
        var b = cells?.Bounds;
        for (int i = 0; i < keys.Length; i++)
        {
            var c = Blueprint.Cubes[i];
            if (b is not { } box || !Fits(c, box, cells.Height))
            {
                states[i] = BlueprintCellState.Outside;
                keys[i] = 0;
                continue;
            }
            int key = CubeCell.Key(box.MinX + c.X, box.MinY + c.Y, box.MinZ + c.Z);
            keys[i] = key;
            indexOfKey[key] = i;
            states[i] = StateOf(c, key);
        }
        Version++;
        Changed?.Invoke();
    }

    /// <summary>A planned cell is inside the house: x and y in the area box, z from the box's lowest cell up to the area
    /// walls' top (the map cubes' highest cell plus the height and one).</summary>
    public static bool Fits(BlueprintCube c, HomeAreaBounds box, int height) =>
        c.X >= 0 && c.Y >= 0 && box.MinX + c.X <= box.MaxX && box.MinY + c.Y <= box.MaxY && c.Z >= 0 &&
        box.MinZ + c.Z <= box.MaxZ + height + 1 && box.MinZ + c.Z <= sbyte.MaxValue;

    BlueprintCellState StateOf(BlueprintCube c, int key)
    {
        if (cells.IsMapCubeAt(key) || !cells.TryCubeItemAtKey(key, out var item) || item == null || item.ItemId == 0)
            return BlueprintCellState.Pending;
        if (item.ItemId != c.ItemId) return BlueprintCellState.Occupied;
        int rot = HouseBlueprint.SnapRotation(cells.TryRotation(key, out var r) ? r : 0f);
        return rot == c.Rotation ? BlueprintCellState.Built : BlueprintCellState.WrongRotation;
    }

    void OnCube(CubeChange change)
    {
        if (!indexOfKey.TryGetValue(change.Key, out int i)) return;
        var now = StateOf(Blueprint.Cubes[i], change.Key);
        if (now == states[i]) return;
        states[i] = now;
        Version++;
        Changed?.Invoke();
    }

    /// <summary>How many cells are in each state.</summary>
    public (int Pending, int Built, int WrongRotation, int Occupied, int Outside) Counts()
    {
        int p = 0, b = 0, w = 0, o = 0, x = 0;
        foreach (var s in states)
            switch (s)
            {
                case BlueprintCellState.Pending: p++; break;
                case BlueprintCellState.Built: b++; break;
                case BlueprintCellState.WrongRotation: w++; break;
                case BlueprintCellState.Occupied: o++; break;
                default: x++; break;
            }
        return (p, b, w, o, x);
    }

    /// <summary>
    /// The items the plan still needs: per item, the cells inside the house that do not hold it yet (pending or taken by
    /// another item; a cube at the wrong rotation only needs turning), with the count <paramref name="stored"/> gives (the
    /// furnishing storage's, <see cref="Hud.FurnishingStock.StoredCount"/>). Sorted by item id. <paramref name="whole"/>:
    /// every cube not built yet, those outside the house too (the plan before the player is in their house).
    /// </summary>
    public List<BlueprintNeed> Needs(Func<int, int> stored, bool whole = false)
    {
        var needed = new SortedDictionary<int, int>();
        for (int i = 0; i < states.Length; i++)
            if (states[i] is BlueprintCellState.Pending or BlueprintCellState.Occupied || (whole && states[i] == BlueprintCellState.Outside))
            {
                int id = Blueprint.Cubes[i].ItemId;
                needed[id] = needed.GetValueOrDefault(id) + 1;
            }
        var list = new List<BlueprintNeed>(needed.Count);
        foreach (var (id, n) in needed) list.Add(new BlueprintNeed(id, n, Math.Max(0, stored?.Invoke(id) ?? 0)));
        return list;
    }
}
