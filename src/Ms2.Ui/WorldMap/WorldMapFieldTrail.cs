namespace Ms2.Ui.WorldMap;

/// <summary>
/// WorldService::FUN_141bd7bf0 (@0x141bd7bf0, worldservice_1.cpp:8161-8163), run at every field entry (:6943): WorldMapManager
/// SelectFieldTile with the field entered, which keeps the last field that has a tile (its own or its parent's). The world map
/// opened in a field without one (a dungeon, a home nobody was led to from a map) shows that field
/// (<see cref="Hud.WorldMapController"/> GetFieldToShow). The client's table is there from the start; ours is read when it is
/// first needed, so the fields entered before are kept in order and given to it then.
/// </summary>
public sealed class WorldMapFieldTrail
{
    readonly List<uint> before = new();     // the fields entered without a table, in order, each once
    WorldMapTable table;

    /// <summary>A field entry; <paramref name="map"/> null while the table is not read.</summary>
    public void Entered(int field, WorldMapTable map)
    {
        if (field <= 0) return;
        uint key = (uint)field;
        before.Remove(key);
        before.Add(key);
        Use(map);
    }

    /// <summary>The table is there (or another one, after a change of the string language): it gets every field kept.</summary>
    public void Use(WorldMapTable map)
    {
        if (map == null) return;
        if (!ReferenceEquals(map, table) || before.Count == 0)
        {
            table = map;
            foreach (uint f in before) map.SelectFieldTile(f);
            return;
        }
        map.SelectFieldTile(before[^1]);
    }
}
