using System;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The home menu's outside (<see cref="IHomeMenuHost"/>): the cube map service's state (<see cref="Ms2.Net.CubeMapInfo"/>: PlotMode is f330,
/// Owner is f1c0), the own player's cube craft (<see cref="Net.LiveSession.CubeCraft"/>) and the home sends. Built by HudScene.OpenHomeMenu.
/// The build mode entry is <see cref="Net.LiveSession.SendCraftModeEnter"/> (MyPC::FUN_14152feb0(1, 0), mypc.cpp:4151-4191), the move field modes 3 / 4 / 5
/// are <see cref="Net.LiveSession.SendRequestMoveFieldMode"/>, CubeCount counts the placed cubes (CubeMapInformationService::CountCubes, cubemapinformationservice_3.cpp:834-845).
/// BeforeDemolish is MyPC::FUN_14152f3c0 (<see cref="FittingDollDemolish.Send"/>).
/// The blueprint checks read the content shutdown flags 0x65 / 0x66 (<see cref="Ms2.Ui.ContentShutdownState.ContentAvailable"/>).
/// SetFreeCamera's camera is the field's CToolCameraMode (<see cref="Net.LiveSession.SetFreeCamera"/>); the hand back's skin rule
/// (FUN_140a6a0d0) is <see cref="Net.LiveSession.TransferItemBound"/>.
/// </summary>
sealed class HomeMenuHost(Net.LiveSession live, Ms2.Ui.Items.ItemDataTable items, Func<int, bool> fieldIsHome, Func<int, bool> feature, Action<int> toggleDialog,
    Action<string> notice, Action<bool> setSaveSlotMode, Action<bool> setCameraHelp, Action<int, int> searchMeratMarket, Action takeScreenshot) : IHomeMenuHost
{
    public bool HasPlayer => live.SelfObjectId >= 0;
    public bool InCubeMode => live.CubeCraft.InCubeMode;
    public int PlotMode => live.CubeMap.PlotMode;
    /// <summary>FUN_1410d5640 (see <see cref="HomeOptionHost.CanChange"/>).</summary>
    public bool CanChange => live.FieldId is int id
        && Ms2.Ui.HomeOptionRows.CanChange(fieldIsHome(id), live.CubeMap.PlotMode == 1, live.CubeMap.Owner, live.OwnAccountId);
    /// <summary>FUN_1410d56a0: the same with the f330 == 1 test inverted.</summary>
    public bool CanEditHome => live.FieldId is int id
        && Ms2.Ui.HomeOptionRows.CanChange(fieldIsHome(id), live.CubeMap.PlotMode != 1, live.CubeMap.Owner, live.OwnAccountId);
    public bool HasService => live.FieldId != null;
    public bool OwnsHome => live.OwnAccountId != 0 && live.CubeMap.Owner == live.OwnAccountId;
    public bool InOwnersHouse => live.Housing.InOwnersHouse;
    /// <summary>FUN_141902580 (uicommon.cpp:1955-1965) over the session's content shutdown.</summary>
    public bool BlueprintAvailable(bool message) => live.ContentShutdown.ContentAvailable(Ms2.Ui.ContentShutdownState.Blueprint, message, ShutdownNotice, () => feature(0xe9));
    /// <summary>IsBlueprintShopAvailable (uicommon.cpp:1969-1978) over the session's content shutdown.</summary>
    public bool BlueprintShopAvailable(bool message) => live.ContentShutdown.ContentAvailable(Ms2.Ui.ContentShutdownState.BlueprintShop, message, ShutdownNotice, () => feature(0xec));
    void ShutdownNotice() => notice(Ms2.Ui.Hud.MessageBoxData.Common(Ms2.Ui.ContentShutdownState.ShutdownNotice));
    public void ToggleDialog(int uiId) => toggleDialog(uiId);
    public bool SendCraftModeOff() => live.SendCraftModeOff();
    public void EnterCraftMode() => live.SendCraftModeEnter();
    public void SendRequestMoveFieldMode(int mode) => live.SendRequestMoveFieldMode(mode);
    public bool DesignHasChanges => live.CubeMap.DesignChanged;
    public int CubeCount => live.PlacedCubeCount;
    public int MaidCubeCount => live.MaidCubeCount;
    public bool FeatureEnabled(int id) => feature(id);
    /// <summary>MyPC::FUN_14152f3c0 (mypc.cpp:4127-4147): the dolls on the own plot hand back the worn items bound off the account.</summary>
    public void BeforeDemolish()
    {
        if (live.OwnPlayer is not { } player || !Godot.GodotObject.IsInstanceValid(player)) return;
        bool hasPlayer = HasPlayer, dead = live.Me is { Dead: true };
        long self = live.CharacterId;
        FittingDollDemolish.Send(live.FittingDolls.All, player.Cubes.Cells, live.OwnAccountId,
            item => FittingDollDemolish.HandBack(item, items?.Get(item.Id), hasPlayer, dead, self, live.TransferItemBound.Bound, live.AccountHasCharacter),
            p => live.SendFittingDoll(p));
    }
    public void SendDemolish() => live.SendHomeDemolish();
    public void SetSaveSlotMode(bool save) => setSaveSlotMode(save);
    public void SearchMeratMarket(int tab, int category) => searchMeratMarket(tab, category);
    /// <summary>UIHomeMenuDialog::SetFreeCamera (@0x140c2afd0, uihomemenudialog.cpp:668-684): CameraMgr::SetPendingMode(6) and OpenDialog(0x4f3e), or
    /// ApplyCamera(the cube map's camera byte) and CloseDialog(0x4f3e).</summary>
    public void SetFreeCamera(bool on)
    {
        live.SetFreeCamera(on);
        setCameraHelp(on);
    }
    public void TakeScreenshot() => takeScreenshot();
    /// <summary>CameraMgr::GetModeType() == 1 (uihomemenudialog.cpp:614). The free camera is mode type 6 (toolcameramode.h:17), so the
    /// client's m_freeCamera button is not selected by it; no recovered mode returns 1.</summary>
    public bool FreeCameraActive => live.CameraModeId == 1;
}
