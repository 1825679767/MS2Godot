namespace Ms2.Ui;

/// <summary>
/// The count of CUGCBuildValidatorCli::vfunc_3 (@0x1408817f0, ugcbuildvalidator.cpp:508-512): the pieces of a furnishing the
/// account owns against the ones that stand in the field. The client counts at every check; ours keeps the last item's answer
/// until the stock or the cube map changes, so a guide step allocates nothing.
/// </summary>
public sealed class FurnishingRoom
{
    Hud.FurnishingStock stock;
    CubeCellMap cubes;
    long stockRevision, cubesRevision;
    int item;
    bool has;

    /// <summary>How often the lists were counted (for the tests).</summary>
    public int Counts { get; private set; }

    /// <summary>One more piece than stand in the field: stored (FUN_1408fc1b0) and stocked (FUN_140dfcb00) exceed the placed.</summary>
    public bool Has(Hud.FurnishingStock of, CubeCellMap map, int itemId)
    {
        if (ReferenceEquals(stock, of) && ReferenceEquals(cubes, map) && stockRevision == of.Revision && cubesRevision == map.Revision && item == itemId)
            return has;
        stock = of;
        cubes = map;
        stockRevision = of.Revision;
        cubesRevision = map.Revision;
        item = itemId;
        Counts++;
        return has = map.CountCubesByItemId(itemId) < of.StoredCount(itemId) + of.StockAmount(itemId);
    }
}
