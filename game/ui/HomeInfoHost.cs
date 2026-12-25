using System;
using System.Linq;
using Ms2.Net;
using Ms2.Net.Wire;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The home info dialog's outside (<see cref="IHomeInfoHost"/>) over the live session: the cube map service
/// (<see cref="Net.LiveSession.CubeMap"/>), the housing state of ResponseCube 0x35 / 0x19, the own bank and doctor calls and the
/// wallet. Built by HudScene.OpenHomeInfo. The leave runs the HUD's UISystemMenuDialog::LeaveHome. The craft mode on is MyPC::FUN_14152feb0(1, 0)
/// (<see cref="Net.LiveSession.SendCraftModeEnter"/>, mypc.cpp:4151-4191), as the home menu's.
/// </summary>
sealed class HomeInfoHost(Net.LiveSession live, Func<int, bool> fieldIsHome, Func<int, bool> feature, Func<bool> hasPlayer,
    Func<long> walletMeso, Func<long> walletMerat, Func<long> depositMax, Action<int> openDialog, Action<int> toggleDialog,
    Action<int> notice, Action leaveHome, Func<int, string> mapName, Func<string, string> apartment = null) : IHomeInfoHost
{
    public bool HasLocalPlayer => hasPlayer() && live.SelfObjectId >= 0;
    public bool InHomeField => live.FieldId is int id && fieldIsHome(id);
    public long OwnAccount => live.OwnAccountId;
    public CubeMapInfo CubeMap => live.CubeMap;
    public bool InCubeMode => live.CubeCraft.InCubeMode;
    public bool InOwnersHouse => live.Housing.InOwnersHouse;
    public bool VoteDoneToday => MsTime.IsNotRecentDayChange(live.Housing.VoteTime, live.ServerTime) == 0;
    public bool Feature(int id) => feature(id);
    /// <summary>FUN_14036d710 (feature 0x61): the red merat feature and its own flag, as the cube bill reads it.</summary>
    public bool FeatureFlag(int id) => feature(Ms2.Ui.Feature.RedMerat) && feature(id);
    public bool BlueprintAvailable => feature(0xe9);
    public string FieldCharacterName(long characterId) => live.FieldUsers().FirstOrDefault(u => u.CharacterId == characterId)?.Name;
    /// <summary>GetAddressText (<see cref="Ms2.Ui.AddressTable.HomeInfoAddress"/>): the map name is CAddressTable::GetText.</summary>
    public string AddressText => Ms2.Ui.AddressTable.HomeInfoAddress(HasLocalPlayer, live.Home, live.CubeMap, live.UgcMaps(), mapName, apartment);
    public int CurrentChannel => live.CurrentChannel;
    public Ms2.Ui.HomeCooldowns Cooldowns => live.HomeCooldowns;
    public long ServerTime => live.ServerTime;
    public long WalletMeso => walletMeso();
    public long WalletMerat => walletMerat();
    public long StoreDepositMax => depositMax();
    public void Send(IOutPacket packet) => live.SendTalk(packet);
    public void OpenDialog(int uiId) => openDialog(uiId);
    public void ToggleDialog(int uiId) => toggleDialog(uiId);
    public void LeaveHome() => leaveHome();
    public void EnterCraftMode() => live.SendCraftModeEnter();
    public void SendCraftModeOff() => live.SendCraftModeOff();
    public void CallBank() => live.CallHomeBank(Ms2.Ui.HomeConvenient.KindBank);
    public void CallDoctor() => live.CallHomeDoctor();
    public void Notice(int commonId) => notice(commonId);
}
