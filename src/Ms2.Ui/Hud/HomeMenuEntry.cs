namespace Ms2.Ui.Hud;

/// <summary>
/// The field entry's decision for the home menu (CUIService::FUN_141ad9e50 @0x141ad9e50, uiservice.cpp:758-769, scene 0x620001d): after the
/// micro-game query FUN_1412755a0 and the local player check (:759-763) it queues the dialogs, 0x4f7c among them when the WorldService
/// map type is 3 (FUN_141bcb1a0, :766-767), and the blueprint market 0x4f7f after it when FUN_1410c3600(2) == 1 (bTab2, plot mode 2,
/// :768-769, <see cref="OpensBlueprintMarket"/>). The micro-game query FUN_1412755a0's early return (:759) is not ported: no ported micro
/// game sets it (as in EventIntroduceController and MassiveEventController). The beauty sub scene 0x620001f's list refreshes the open menu
/// in the own home (:784-788, <see cref="RefreshOnBeautyScene"/>).
/// The leave side is <see cref="HomeMenuDialogController"/>'s close at the scene leave (<see cref="SceneChange.SceneLeft"/>, and the field unload, UISceneGamePlay::vfunc_56, uiscenegame.cpp:1150): UISceneGame::vfunc_49 (@0x141ac74f0, uiscenegame.cpp:209-219) calls
/// FUN_141ada610(0x620001d) (@0x141ada610, uiservice.cpp:1142-1153), which runs CloseClosableDialogs (@0x141adc050, :1496): every dialog
/// without flag 2 is closed by vfunc_68 (0x4f7c sets only flag 0, uihomemenudialog.cpp:225); FUN_141adad20's list (:860) does not hold 0x4f7c.
/// </summary>
public static class HomeMenuEntry
{
    public const int HomeMapType = 3;

    /// <summary>The map type the home dialogs' entry tests read for a field. The Design Lab's data says map type 3 (a build room, so
    /// the cube layer is on) but it is no home: no owner, no plot, so the home menu and the home info do not open there (our own
    /// rule, the retail client has no such room). Any other field gives its own map type.</summary>
    public static int EntryMapType(int fieldId, int mapType)
        => fieldId == Ms2.Formats.World.DesignLabField.MapId ? 0 : mapType;

    /// <summary>Whether the interior build dialog (the UGC map package item's box) works in a field: a home, and the Design Lab's room
    /// (our own feature: its cube layer is the build mode, and a field data of map type 3 is what makes it one). It is the one test that
    /// takes the room in; <see cref="EntryMapType"/> keeps the home menus and the home info shut there, and homes read the same as before.</summary>
    public static bool AllowsInteriorBuild(int fieldId, int mapType)
        => EntryMapType(fieldId, mapType) == HomeMapType || (fieldId == Ms2.Formats.World.DesignLabField.MapId && mapType == HomeMapType);

    /// <summary>Whether the entry opens the menu. <paramref name="mapType"/> null = no field data; <paramref name="hasLocalPlayer"/> is
    /// GetLocalPlayer() != 0 (:760-763); <paramref name="menuOpen"/> = the dialog is already open (a second queued open does nothing).</summary>
    public static bool Decide(int? mapType, bool hasLocalPlayer, bool menuOpen)
        => hasLocalPlayer && mapType == HomeMapType && !menuOpen;

    /// <summary>The 0x4f7f open that follows 0x4f7c in the same list (uiservice.cpp:766-769): the home map type, the local player, and
    /// bTab2 = FUN_1410c3600(2) == 1, the CubeMap plot mode 2. <paramref name="marketOpen"/> = the market is already open.</summary>
    public static bool OpensBlueprintMarket(int? mapType, bool hasLocalPlayer, int plotMode, bool marketOpen)
        => hasLocalPlayer && mapType == HomeMapType && plotMode == 2 && !marketOpen;

    /// <summary>The beauty sub scene's open list (scene 0x620001f, uiservice.cpp:784-788): in the own home (FUN_1418fd280,
    /// uicommon.cpp:353) the home menu, when it exists (GetHomeMenuDialog(0x4f7c)), runs FUN_140c296e0(true) (@0x140c296e0,
    /// uihomemenudialog.cpp:351) = Refresh(true): the state frame, the free camera off, the buttons. Returns whether it ran.</summary>
    public static bool RefreshOnBeautyScene(HomeMenuDialogController menu, bool ownHome)
    {
        if (!ownHome || menu == null || menu.IsClosed) return false;
        menu.Refresh(true);
        return true;
    }

    /// <summary>The menu's turn in CloseClosableDialogs (@0x141adc050, uiservice.cpp:1496), for <see cref="SceneChange.SceneLeft"/>: closes the open menu
    /// (flag 0 only, uihomemenudialog.cpp:225). <paramref name="current"/> gives the open menu or null. The HUD's field unload calls it too.</summary>
    public static Action SceneLeaveHandler(Func<HomeMenuDialogController> current) => () => current()?.CloseAtSceneLeave();

    /// <summary>CUIService::FUN_141ad9e50 (@0x141ad9e50, uiservice.cpp:759-767): the client opens 0x4f7c after LoadUgcMap
    /// populates CubeMap owner and PlotMode. When the menu already loaded during WorldLoadComplete before LoadUgcMap arrived
    /// (e.g. same-map re-entry into Design Mode), OnLoadComplete saw !OwnsHome and rendered "other"; refreshing once LoadUgcMap
    /// arrives re-runs UIHomeMenuDialog::Refresh (@0x140c29600, uihomemenudialog.cpp:339-348) so the movie switches to
    /// "design" / "default" / "blueprint" and updates button states. Returns whether a refresh ran.</summary>
    public static bool RefreshOnUgcMap(HomeMenuDialogController menu)
    {
        if (menu == null || menu.IsClosed) return false;
        if (menu.CallMovie == null && menu.Host?.Entity == null) return false;
        menu.Refresh(menu.IsCraftMode());
        return true;
    }
}
