using System;
using Ms2.Formats.Model;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The home option dialog's outside (<see cref="IHomeOptionHost"/>): the cube map service's rows (<see cref="Net.LiveSession.HomeRows"/>,
/// ResponseCube 0x2a / 0x2b), CanChange (CubeMapInformationService::FUN_1410d5640, cubemapinformationservice_3.cpp:1186) and the home's
/// open type and password (<see cref="Net.LiveSession.Home"/>). The service exists in the game scene (RegisterServices), taken here as a field being loaded.
/// The movie is <see cref="Ms2.Ui.Hud.HomeOptionDialogController"/> (HudScene.OpenHomeOption; opened by the home menu's OnHomePriority). The service owner (f1c0) and f330
/// are <see cref="Ms2.Net.CubeMapInfo"/>'s Owner and PlotMode, set from LoadUgcMap's nOwner and nF (scenestategame.cpp:2252, 2258).
/// </summary>
sealed class HomeOptionHost(Net.LiveSession live, GameOptionHost options, Func<int, bool> fieldIsHome) : IHomeOptionHost
{
    public bool HasService => live.FieldId != null;
    /// <summary>FUN_1410d2f10 (CFieldData::FUN_140374410 of the field id: map type 3), FUN_1410c35c0, FUN_1410c3180 == DAT_143ab2820.</summary>
    public bool CanChange => live.FieldId is int id
        && Ms2.Ui.HomeOptionRows.CanChange(fieldIsHome(id), live.CubeMap.PlotMode == 1, live.CubeMap.Owner, live.OwnAccountId);
    /// <summary>FUN_1418fd280 (uicommon.cpp:353): the own account is known and is the service's owner (FUN_1410c3180).</summary>
    public bool OwnsHome => live.OwnAccountId != 0 && live.CubeMap.Owner == live.OwnAccountId;
    public void SendKickUsers() => live.SendHomeKickUsers();
    public int? OpenType => live.Home.OpenType;
    public bool IsGms2 => live.GameProfile.IsGms2;
    public bool? Password => live.Home.PasswordRuns(live.ServerTime);
    public bool RowOn(int row) => live.HomeRows.RowOn(row);
    public int RowLevel(int row) => live.HomeRows.RowLevel(row);
    public bool SendHouseSetting(int kind, string value, bool flag)
    {
        if (live.SelfObjectId < 0) return false;
        options.SendHouseSetting(kind, value, flag);
        return true;
    }
    public void SendRow(int row, bool on, int level) => live.SendHomeOptionRow(row, on, level);

    /// <summary>CFieldData::FUN_140374410: the field's map type is 3 (home).</summary>
    public static bool FieldIsHome(Ms2.Formats.Pack.PackSet packs, int id) =>
        Ms2.Formats.World.FieldData.FindById(packs, id) is { } fd && Ms2.Ui.Hud.HomeMenuEntry.EntryMapType(fd.Id, fd.MapType) == 3;

    /// <summary>Where the interior build dialog opens: a home, and the Design Lab's room (<see cref="Ms2.Ui.Hud.HomeMenuEntry.AllowsInteriorBuild"/>).</summary>
    public static bool FieldAllowsInteriorBuild(Ms2.Formats.Pack.PackSet packs, int id) =>
        Ms2.Formats.World.FieldData.FindById(packs, id) is { } fd && Ms2.Ui.Hud.HomeMenuEntry.AllowsInteriorBuild(fd.Id, fd.MapType);
}
