using System.Collections.Generic;
using Ms2.Net.Packets;

namespace Ms2.Ui;

/// <summary>
/// The home option rows CubeMapInformationService keeps: the on/off map at +0x368 (FUN_1410c3e00 reads, FUN_1410c3e40 writes) and
/// the level map at +0x378 (FUN_1410c3e80 / FUN_1410c3f10), as ResponseCube 0x2a / 0x2b fill them (scenestategame.cpp:10619-10633).
/// The client keeps one store, which OnLoadUgcMap (@0x14170e800, scenestategame.cpp:2168) fills from the field's cube map packet as
/// well, so this is a view over the <see cref="Ms2.Net.CubeMapInfo"/> that holds it: a row set by a packet and a row loaded with a
/// fresh home read the same, and so does the pet and potion rule (FUN_1410c3cd0).
/// A row never sent reads as off and level 0 (the on map's operator[] inserts a 0; the level getter returns 0 when the key is missing,
/// cubemapinformationservice_3.cpp:1076-1085). The service's ctor and its reset put rows 0 to 8 at off and 0 (:196, :5455-5475).
/// </summary>
public sealed class HomeOptionRows
{
    readonly Ms2.Net.CubeMapInfo map;

    public HomeOptionRows(Ms2.Net.CubeMapInfo map = null) => this.map = map ?? new Ms2.Net.CubeMapInfo();

    /// <summary>FUN_1410c3e00(row).</summary>
    public bool RowOn(int row) => map.PermissionSet(row);

    /// <summary>FUN_1410c3e80(row): 0 when the row was never set.</summary>
    public int RowLevel(int row) => map.PermissionValue(row);

    public void Apply(ResponseCubeRowSwitch m) { if (m != null) map.SetPermission(m.Row, m.On); }
    public void Apply(ResponseCubeRowLevel m) { if (m != null) map.SetPermissionValue(m.Row, m.Level); }

    /// <summary>The service's reset (:5455-5475): rows 0 to 8 off and level 0. f330 and the owner (f1c0) live in <see cref="Ms2.Net.CubeMapInfo"/> (PlotMode, Owner), which OnLoadUgcMap fills and the field teardown resets.</summary>
    public void Reset() => map.ResetPermissions();

    /// <summary>CubeMapInformationService::FUN_1410d0310 (@0x1410d0310, cubemapinformationservice_3.cpp:5428-5480), the whole reset: the cube map's
    /// values (<paramref name="map"/>: owner f1c0, plot mode f330, the house info) and these rows. The client runs it at OnShutdown (:1105, GameToLogin) and
    /// at each field teardown (FUN_1410b76a0, worldservice_1.cpp:10015). STILL-OPEN: the rest of its body (the physics actors, entity maps and timers) is not modelled.</summary>
    public void ResetService(Ms2.Net.CubeMapInfo map) { map?.Reset(); Reset(); }

    /// <summary>
    /// UIGameMenuDialog::UpdateContractAndHomeMenu's home button (@0x141937ed0, uigamemenudialog.cpp:1158-1175; the click re-asks the same,
    /// FUN_14193b750, :1841-1849): enabled in a home map whose f330 is not 1 and whose owner is not the local account (visiting another
    /// account's home); anywhere else the field's homeReturnable.
    /// </summary>
    public static bool HomeReturnShown(bool fieldIsHome, bool f330IsOne, long serviceOwner, long ownAccount, bool homeReturnable)
        => fieldIsHome && !f330IsOne && serviceOwner != ownAccount ? true : homeReturnable;

    /// <summary>
    /// CubeMapInformationService::FUN_1410d5640 (@0x1410d5640, :1186), UIHomeOptionDialog's CanChange: the field is a home map
    /// (CFieldData::FUN_140374410, m_nMapType 3), the service's f330 is not 1 (FUN_1410c35c0), and the service's owner
    /// (FUN_1410c3180) is the local account (DAT_143ab2820). Checked in that order.
    /// </summary>
    public static bool CanChange(bool fieldIsHome, bool f330IsOne, long serviceOwner, long ownAccount)
    {
        if (!fieldIsHome) return false;
        if (f330IsOne) return false;
        return serviceOwner == ownAccount;
    }

    /// <summary>
    /// The gathering success rate's own-house test (server MasteryManager.GatherSuccessRate: myHome =
    /// homeField.OwnerId == session.AccountId); true outside a house map. No f330 test: a PlotMode 1 own house still
    /// rolls the own rate. An owner not known yet (0, or no own account id) counts as own, so entering the own house
    /// never shows the visitor rate for a frame.
    /// </summary>
    public static bool GatheringMyHome(bool fieldIsHome, long serviceOwner, long ownAccount) =>
        !fieldIsHome || serviceOwner == 0 || ownAccount == 0 || serviceOwner == ownAccount;
}
