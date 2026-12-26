using System.Numerics;

namespace Ms2.Ui;

/// <summary>
/// The lifts that are placed cubes: a lift the player puts down comes back as a cube whose place answer has the liftable byte
/// (Cube field4c), beside a lift made by name (Liftable mode 3). When the cube's entity is made,
/// CubeMapInformationService::FUN_1410cf5c0 (@0x1410cf5c0, cubemapinformationservice_3.cpp:5689-5696) binds the lift named
/// "%d_%d" (the cube's kind and cell key) to it (<see cref="LiftableObjects.BindCube"/>), so it can be lifted again; when the
/// cube goes, its lift goes (worldservice_1.cpp:3526-3533). Follows one field's cube map until <see cref="Detach"/>.
/// <para>Ours makes a cube at once and holds the Liftable updates until the field's entities are attached, so the cubes that
/// stand then are bound after the held updates (<see cref="LiftableObjects.FieldAttached"/>); in the client their entities are
/// made after both.</para>
/// </summary>
public sealed class CubeLifts
{
    /// <summary>m_fRange without the entity's ActionDistance (0xf39fa2a1, liftableobject.cpp:191-194).</summary>
    public const float DefaultRange = 150f;

    readonly CubeCellMap cells;
    readonly LiftableObjects lifts;
    readonly Func<int, float> rangeOf;
    // the standing lift cubes' names, by cell key: a removed cube's kind is gone when its change comes
    readonly Dictionary<int, string> names = new();

    /// <param name="rangeOf">The ActionDistance of the entity an item's cube makes; null: 150 for each.</param>
    public CubeLifts(CubeCellMap cells, LiftableObjects lifts, Func<int, float> rangeOf = null)
    {
        this.cells = cells;
        this.lifts = lifts;
        this.rangeOf = rangeOf;
        cells.Changed += OnChanged;
        lifts.FieldAttached += BindStanding;
        lifts.ListRemoved += OnListRemoved;
        foreach (int key in cells.PlacedKeys) Take(key);
        BindStanding();
    }

    public void Detach()
    {
        cells.Changed -= OnChanged;
        lifts.FieldAttached -= BindStanding;
        lifts.ListRemoved -= OnListRemoved;
    }

    /// <summary>The name of the lift the cube at the key is, null for a cube that is none.</summary>
    public string NameAt(int key) => names.TryGetValue(key, out var n) ? n : null;

    bool Take(int key)
    {
        if (!cells.TryTraits(key, out var t) || !t.Lift) return false;
        names[key] = FunctionCubes.Key(t.Kind, key);
        return true;
    }

    void OnChanged(CubeChange c)
    {
        if (c.Kind == CubeChangeKind.Placed) { if (Take(c.Key)) Bind(c.Key); }
        else if (c.Kind == CubeChangeKind.Removed && names.Remove(c.Key, out var name)) lifts.CubeGone(name);
    }

    void BindStanding()
    {
        foreach (int key in names.Keys) Bind(key);
    }

    void Bind(int key)
    {
        if (!cells.TryCubeItemAtKey(key, out var item) || item == null) return;
        var (x, y, z) = CubeCell.Unpack(key);
        lifts.BindCube(names[key], key, new Ms2.Formats.Model.Vec3(x * CubeCell.Size, y * CubeCell.Size, z * CubeCell.Size),
            rangeOf?.Invoke(item.ItemId) ?? DefaultRange, item.ItemId);
    }

    void OnListRemoved(Ms2.Formats.Model.Vec3 at) =>
        cells.RemoveCube(CubeCell.Key(new Vector3((float)at.X, (float)at.Y, (float)at.Z)), keep: false);
}
