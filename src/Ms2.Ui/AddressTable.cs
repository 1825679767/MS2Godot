using System;
using Ms2.Formats.World;
using Ms2.Net;
using Ms2.Net.Packets;
using Ms2.Quest;

namespace Ms2.Ui;

/// <summary>
/// CAddressTable's text half (addresstable.cpp:192-236) and the callers that build a home's address with it. GetText
/// (@0x140979570) is CStringTable FUN_141811980(3, id), the map name table, so it is the caller's map name lookup. The group
/// check is FUN_1408a0d30 (@0x1408a0d30, ugcmapdata_1.cpp:221-229), <see cref="UgcMapTable.GroupOf"/>. The address rows
/// (GetAddress, the address xml) are not read by any of these.
/// </summary>
public static class AddressTable
{
    /// <summary>The separator FormatChecked and FormatBuddy put between the map name and the argument ("{0} \x2014 {1}").</summary>
    public const string Separator = " — ";

    /// <summary>The common string keys of the global client's apartment texts (its ids 0x7e7 and 0x7e8; the Korean client's code reads neither).</summary>
    public const string ApartmentAddressKey = "s_myhouse_address_with_room", ApartmentNameKey = "s_myhouse_name_with_room";

    /// <summary>The global client's Unk_SplitHouseNumber (0x14050a160): a house number counts 1000 rooms to a building, both from 1.</summary>
    public static (int Building, int Room) SplitHouse(int house) => ((house - 1) / 1000 + 1, (house - 1) % 1000 + 1);

    /// <summary>The global client's Unk_IsApartment (0x14050ab50): the group's sellType is 2.</summary>
    public static bool IsApartment(UgcMapTable maps, int map, int group) => maps?.SellTypeOf(map, group) == 2;

    /// <summary>The global client's name of a home in an apartment (0x14050aa50): building, room, name.</summary>
    public static string ApartmentName(Func<string, string> apartment, int house, string name)
    {
        var (building, room) = SplitHouse(house);
        return ClientFormat.Format(apartment(ApartmentNameKey) ?? "", building, room, name ?? "");
    }

    /// <summary>GetTextChecked (@0x1409795f0, :199-206): the map's name when the map has the group, else "". The third argument, the
    /// house number, is unused on the Korean client. The global client (0x14050a1a0) names building and room for an apartment;
    /// <paramref name="apartment"/> is its common strings by key, and null on Korean data.</summary>
    public static string GetTextChecked(UgcMapTable maps, Func<int, string> mapName, int map, int group, int house = 0,
        Func<string, string> apartment = null)
    {
        if (maps?.GroupOf(map, group) == null) return "";
        string text = mapName?.Invoke(map) ?? "";
        if (apartment == null || !IsApartment(maps, map, group)) return text;
        var (building, room) = SplitHouse(house);
        return ClientFormat.Format(apartment(ApartmentAddressKey) ?? "", text, building, room);
    }

    /// <summary>FormatChecked (@0x1409796e0, :209-215): the argument alone when GetTextChecked is empty, else
    /// "{map name} — {argument}".</summary>
    public static string FormatChecked(UgcMapTable maps, Func<int, string> mapName, int map, int group, string arg, int house = 0,
        Func<string, string> apartment = null) => Join(GetTextChecked(maps, mapName, map, group, house, apartment), arg);

    /// <summary>FormatBuddy (@0x1409798a0, :229-236): as FormatChecked, but the map name is empty when the character's buddy
    /// entry (CBuddyManager::FindByAccount) is blocked (GetBuddyText @0x1409797c0, FUN_1401cc5b0).</summary>
    public static string FormatBuddy(BuddyInfo buddy, UgcMapTable maps, Func<int, string> mapName, int map, int group, string arg,
        int house = 0, Func<string, string> apartment = null) =>
        Join(buddy is { Blocked: true } ? "" : GetTextChecked(maps, mapName, map, group, house, apartment), arg);

    static string Join(string name, string arg) => name.Length == 0 ? arg ?? "" : name + Separator + (arg ?? "");

    /// <summary>MyPC::FUN_141527ed0 (@0x141527ed0, mypc.cpp:2104-2113): the pc has the info, a home, and +0x20 or +0x24 set.</summary>
    public static bool HasPlot(OwnHome home) =>
        home?.Info is { } i && !home.HasNoHome && (i.Field20 != 0 || i.Field24 != 0);

    /// <summary>MyPC::GetHomeAddress (@0x1415281c0, mypc.cpp:2177-2187): with a home, FormatChecked(+0x20, +0x24, 0, +0x28),
    /// else "". The global client passes the house number (its +0x28).</summary>
    public static string HomeAddress(OwnHome home, UgcMapTable maps, Func<int, string> mapName, Func<string, string> apartment = null) =>
        home == null || home.HasNoHome || home.Info is not { } i ? "" : FormatChecked(maps, mapName, i.Field20, i.Field24, i.Field28, i.House, apartment);

    /// <summary>MyPC::GetHomeName (@0x141528330): the home info's name; the global client names building and room for an apartment.</summary>
    public static string HomeName(ResponseCubeHomeInfo info, UgcMapTable maps, Func<string, string> apartment = null) =>
        info == null ? "" : apartment != null && IsApartment(maps, info.Field20, info.Field24) ? ApartmentName(apartment, info.House, info.Field28)
            : info.Field28 ?? "";

    /// <summary>CubeMapInformationService::FUN_1410c3330 (@0x1410c3330): the cube map's name (s1c8), or "" where the client takes the
    /// field's name. The global client names building and room when the house info's kind (f1d8) is 2.</summary>
    public static string FieldHouseName(CubeMapInfo cubeMap, Func<string, string> apartment = null)
    {
        string name = cubeMap?.Name ?? "";
        return apartment != null && name != "" && cubeMap.HeadByte == 2 ? ApartmentName(apartment, cubeMap.MapId, name) : name;
    }

    /// <summary>
    /// UIHomeInfoDialog::GetAddressText (@0x1412c7140, uihomeinfodialog.cpp:540-555): the cube map's name (s1c8); with a local
    /// player that has a plot (<see cref="HasPlot"/>) FormatChecked(f1b8, f1b4, f1b0, s1c8). f1b8 is the LoadUgcMap house info's
    /// fourth i32 (<see cref="CubeMapInfo.PlotMap"/>, FUN_1410c3160(nE)) and f1b4 the third (<see cref="CubeMapInfo.PlotGroup"/>,
    /// FUN_1410c3120(nD)); the client reads f1b8 as the map and f1b4 as the group, as FUN_141902ac0 (uicommon.cpp:2069-2080) and
    /// the save slot dialog's FUN_1408a06a0(f1b8, f1b4) do.
    /// </summary>
    public static string HomeInfoAddress(bool hasPlayer, OwnHome home, CubeMapInfo cubeMap, UgcMapTable maps, Func<int, string> mapName,
        Func<string, string> apartment = null)
    {
        string name = cubeMap?.Name ?? "";
        if (!hasPlayer || cubeMap == null || !HasPlot(home)) return name;
        return FormatChecked(maps, mapName, cubeMap.PlotMap, cubeMap.PlotGroup, name, cubeMap.MapId, apartment);
    }

    /// <summary>
    /// CProxyGameObject::FUN_1416c2600 (@0x1416c2600, proxygameobject.cpp:317-344), the nearby tab's address: the local player's
    /// GetHomeAddress; for another character its buddy entry's home (FindByAccount) replaces the proxy's; a map above 0 gives
    /// FormatChecked when the map has the group, else ""; a map of 0 or less gives the home name.
    /// </summary>
    public static string ProxyAddress(bool self, string ownAddress, BuddyInfo buddy, int map, int group, string homeName,
        UgcMapTable maps, Func<int, string> mapName, int house = 0, Func<string, string> apartment = null)
    {
        if (self) return ownAddress ?? "";
        if (buddy != null) { map = buddy.HomeMapId; homeName = buddy.HomeName; group = buddy.HomePlot; house = buddy.HomeApartment; }
        if (map > 0) return maps?.GroupOf(map, group) != null ? FormatChecked(maps, mapName, map, group, homeName, house, apartment) : "";
        return homeName ?? "";
    }
}
