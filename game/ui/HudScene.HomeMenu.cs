using Godot;
using Ms2.Formats.World;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIHomeMenuDialog (0x4f7c, movie uihomemenudialog, uihomemenudialog.cpp) over <see cref="HomeMenuHost"/>. Its menu entries reach the home
/// option dialog (<see cref="ToggleHomeOption"/>, OnHomePriority @0x140c2a370). OnHomeAttribute reaches the home inside option dialog (<see cref="ToggleHomeInsideOption"/>). OnBlueprintExport (@0x140c2a6a0,
/// uihomemenudialog.cpp:570) toggles the blueprint creation dialog (0x4f7b, <see cref="OpenBlueprintCreate"/> for a new blueprint). The field entry opens it in a home field (<see cref="OpenHomeMenuOnEntry"/>) and the game scene's leave closes it (<see cref="CloseHomeMenuOnLeave"/>, from <see cref="OnSceneLeft"/>), and so does every field unload (<see cref="CloseClosableDialogs"/>); the next home field's entry opens it again. The game menu's home entry in the own home toggles the
/// design and blueprint modes through it (FUN_14193e9c0, uigamemenudialog.cpp:2475-2480; <see cref="HomeReturnMenu"/>). The beauty sub scene's entry refreshes it in the own home
/// (<see cref="RefreshHomeMenuOnBeautyScene"/>, uiservice.cpp:784-788).
/// </summary>
public partial class HudScene
{
    HomeMenuDialogController homeMenu;
    MovieDialog homeMenuMovie;

    bool HomeMenuOpen => homeMenuMovie != null && homeMenu?.IsClosed == false;

    /// <summary>CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:758-769): the entry into the game scene opens the menu by
    /// <see cref="HomeMenuEntry.Decide"/> (the micro-game query FUN_1412755a0 is not ported, see there).</summary>
    void OpenHomeMenuOnEntry()
    {
        if (HomeMenuEntry.Decide(HomeMenuEntryMapType(), hudModel.HasLocalPlayer, HomeMenuOpen)) OpenHomeMenu();
    }

    int? HomeMenuEntryMapType()
    {
        FieldData fd = null;
        try { fd = FieldData.FindByXBlock(assets.Packs, xblock); } catch (Exception ex) { GD.PushWarning("home menu field data: " + ex.Message); }
        return fd == null ? null : HomeMenuEntry.EntryMapType(fd.Id, fd.MapType);
    }

    /// <summary>uiservice.cpp:768-769: in plot mode 2 (bTab2) the blueprint market 0x4f7f follows 0x4f7c in the entry's list. Runs from the
    /// list that waits for LoadUgcMap's plot mode and the local player (<see cref="homeOpenListPending"/>).</summary>
    void OpenBlueprintMarketOnEntry()
    {
        var live = Net.LiveSession.Instance;
        if (live?.CubeMap == null) return;
        if (HomeMenuEntry.OpensBlueprintMarket(HomeMenuEntryMapType(), hudModel.HasLocalPlayer, live.CubeMap.PlotMode, blueprintMarket is { IsClosed: false }))
            OpenBlueprintMarket();
    }

    /// <summary>The beauty sub scene 0x620001f's open list (uiservice.cpp:784-788): <see cref="HomeMenuEntry.RefreshOnBeautyScene"/>.</summary>
    void RefreshHomeMenuOnBeautyScene()
        => HomeMenuEntry.RefreshOnBeautyScene(HomeMenuOpen ? homeMenu : null, Net.LiveSession.Instance?.OwnsHome == true);

    /// <summary>UISceneGame::vfunc_49 (@0x141ac74f0, uiscenegame.cpp:218): FUN_141ada610(0x620001d) runs CloseClosableDialogs (uiservice.cpp:1496),
    /// which closes 0x4f7c (flag 2 unset) with vfunc_68. That runs at a scene-state change (<see cref="SceneChange.SceneLeft"/>) and at the field
    /// unload (UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150, <see cref="CloseClosableDialogs"/>).</summary>
    Action CloseHomeMenuOnLeave => homeMenuLeave ??= HomeMenuEntry.SceneLeaveHandler(() => HomeMenuOpen ? homeMenu : null);
    Action homeMenuLeave;

    /// <summary>The live harness's home demolish: the menu's OnHomeDemolish box as its entry opens it; false when the menu is not open.</summary>
    public bool OpenHomeDemolishScripted()
    {
        if (!HomeMenuOpen) return false;
        homeMenu.OnHomeDemolish();
        return true;
    }

    void ToggleHomeMenu()
    {
        if (HomeMenuOpen) homeMenu.Close();
        else OpenHomeMenu();
    }

    void OpenHomeMenu()
    {
        if (GuideRefusesOpen("HomeMenuDialog")) return;
        if (liveHome == null) return;
        if (commonStrings == null) SystemMenuFacts();
        if (homeMenuMovie != null)
        {
            homeMenuMovie.Host.Unload();
            homeMenuMovie.QueueFree();
            homeMenuMovie = null;
        }
        var host = new HomeMenuHost(liveHome, hudModel.Tables.Items, id => HomeOptionHost.FieldIsHome(assets.Packs, id), hudModel.IsFeatureEnabled,
            id =>
            {
                if (id == HomeMenuDialogController.HomeOptionId) ToggleHomeOption();
                else if (id == HomeMenuDialogController.HomeAttributeId) ToggleHomeInsideOption();
                else if (id == HomeMenuDialogController.BlueprintExportId)   // OnBlueprintExport: ToggleDialog(0x4f7b)
                {
                    if (blueprintCreate is { IsClosed: false }) blueprintCreate.Close();
                    else OpenBlueprintCreate(0);
                }
            }, SystemNoticeText, SetHomeSaveSlotMode, SetCameraModeHelp, OpenMeratMarketCategory, () => TakeGameScreenshot());
        var c = homeMenu = new HomeMenuDialogController(host) { SystemNotice = SystemNoticeText };
        var m = homeMenuMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (homeMenuMovie == m) homeMenuMovie = null;
        };
        uiRoot.AddChild(m);
    }
}
