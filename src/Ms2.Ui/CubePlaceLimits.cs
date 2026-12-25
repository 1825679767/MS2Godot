using System;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2.Ui;

/// <summary>
/// The answers of CubeMapInformationService::FUN_1410d27c0 (@0x1410d27c0, cubemapinformationservice_3.cpp:4603-4668) for the
/// build validator: whether the own plot still has room for a building (mode 0), a maid (1), a trigger tool (2) or an
/// install npc (4). The client walks the whole plot at every check; ours keeps an answer until the cube map changes
/// (<see cref="CubeCellMap.Revision"/>) or another field, plot, account or table is asked for, so a guide step reads a kept
/// value and allocates nothing.
/// </summary>
public sealed class CubePlaceLimits
{
    public const int Building = 0, Maid = 1, TriggerTool = 2, InstallNpc = 4;
    const int Modes = 5;

    readonly bool?[] room = new bool?[Modes];
    readonly Func<int, bool>[] kinds = new Func<int, bool>[Modes];
    readonly Func<int, UgcMapTable.UgcGroup> groupOf;
    static readonly Func<UgcMapTable.UgcGroup, int> HeightOf = g => g.HeightLimit;
    readonly Func<UgcMapTable.UgcGroup, int>[] limits = new Func<UgcMapTable.UgcGroup, int>[Modes];

    // what the kept answers were counted from
    CubeBuildContext from;
    CubeCellMap cubes;
    UgcMapTable maps;
    long revision, account;
    int field, mapId;
    bool indoor;

    /// <summary>How often a plot was walked (for the tests: a check without a change walks none).</summary>
    public int Walks { get; private set; }

    public CubePlaceLimits()
    {
        groupOf = g => maps.GroupOf(field, g);
        for (int i = 0; i < Modes; i++)
        {
            int mode = i;
            kinds[i] = id => IsKind(mode, id);
            limits[i] = g => HousingPointDialogController.PlaceLimit(mode, g);
        }
    }

    /// <summary>FUN_1410d27c0(own account, <paramref name="mode"/>): room under the limit; a limit of 0, no own plot and a
    /// field without a UGC map have none. Null when the UGC map table did not load.</summary>
    public bool? HasRoom(CubeBuildContext c, int mode)
    {
        if (c.UgcMaps == null) return null;
        if (!ReferenceEquals(from, c) || !ReferenceEquals(cubes, c.Cubes) || !ReferenceEquals(maps, c.UgcMaps) || revision != c.Cubes.Revision
            || account != c.AccountId || field != c.FieldId || mapId != c.CubeMapId || indoor != c.IsIndoor)
        {
            from = c;
            cubes = c.Cubes;
            maps = c.UgcMaps;
            revision = c.Cubes.Revision;
            account = c.AccountId;
            field = c.FieldId;
            mapId = c.CubeMapId;
            indoor = c.IsIndoor;
            Array.Clear(room);
        }
        if (room[mode] is { } known) return known;
        Walks++;
        bool has = cubes.PlaceCount(account, mapId, indoor, groupOf, HeightOf, limits[mode], kinds[mode], out _, out _);
        room[mode] = has;
        return has;
    }

    /// <summary>
    /// FUN_1410d27c0(<paramref name="account"/>, <paramref name="mode"/>)'s two numbers, for a window that shows them
    /// (UIUGCHousingPointDialog::vfunc_84, uiugchousingpointdialog.cpp:335-337): only the account's own first plot counts, one walk
    /// over its columns up to the build height. 0 / 0 without an own plot or without the UGC map table.
    /// </summary>
    public static (int Count, int Limit) CountOf(CubeCellMap cubes, UgcMapTable maps, long account, int fieldId, int mapId, bool indoor,
        Func<int, Items.ItemData> itemOf, Func<int, ObjectData> objectOf, int mode)
    {
        if (cubes == null || maps == null) return (0, 0);
        cubes.PlaceCount(account, mapId, indoor, g => maps.GroupOf(fieldId, g), HeightOf, g => HousingPointDialogController.PlaceLimit(mode, g),
            id => IsKind(mode, id, itemOf, objectOf), out int count, out int limit);
        return (count, limit);
    }

    // the item tests of the modes: FUN_14053f9c0 (type 6 subtype 4), FUN_1408b5620, FUN_1408b5820, FUN_1408b5f70
    bool IsKind(int mode, int itemId) => IsKind(mode, itemId, from.ItemDataOf, from.ObjectDataOf);

    static bool IsKind(int mode, int itemId, Func<int, Items.ItemData> itemOf, Func<int, ObjectData> objectOf)
    {
        if (itemId == 0 || itemOf?.Invoke(itemId) is not { } data) return false;
        if (mode == Building) return HouseDemolishDialogController.IsBuilding(data.Type, data.Subtype);
        return data.InstallObjCode != 0 && HousingPointDialogController.PlaceKind(mode, data, objectOf?.Invoke(data.InstallObjCode)?.Cube);
    }
}
