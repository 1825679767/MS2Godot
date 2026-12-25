using System;
using System.Linq;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The home ownership windows: the plot window UIRealEstateDialog (0x4e76, movie uirealestatedialog), its forfeit window
/// UIRealEstateSell (0x4e82) and the interior size panel UIHomeResizeDialog (0x4f7e). The game menu's OnContract toggles the plot
/// window on the own plot (uigamemenudialog.cpp:2170-2183); the plot window's sell button and the talk's ToggleSellUgcMapDialog
/// toggle the forfeit window; the game scene's open list opens the size panel in the own house in plot mode 3
/// (uiservice.cpp:759-762). ResponseCube 4 / 0x14 / the resize answers reach them through the live session's home events.
/// </summary>
public partial class HudScene
{
    RealEstateDialogController realEstate;
    MovieDialog realEstateMovie;
    RealEstateSellController realEstateSell;
    MovieDialog realEstateSellMovie;
    HomeResizeDialogController homeResize;
    MovieDialog homeResizeMovie;
    Ms2.Formats.World.HousingExtendTable housingExtend;
    bool housingExtendTried;
    Action unbindRealEstate;
    bool homeOpenListPending;

    bool RealEstateOpen => realEstateMovie != null && realEstate?.IsClosed == false;
    bool RealEstateSellOpen => realEstateSellMovie != null && realEstateSell?.IsClosed == false;
    bool HomeResizeOpen => homeResizeMovie != null && homeResize?.IsClosed == false;

    /// <summary>The home events of the three windows (UIUGCEventDispatcher vfunc_5 / vfunc_6 / vfunc_7, the resize fills and the
    /// talk's sell toggle) and the game menu's home entry; undone by <see cref="UnbindRealEstate"/>.</summary>
    void BindRealEstate(Net.LiveSession live)
    {
        UnbindRealEstate();
        Action<bool> onInfo = changed => { if (RealEstateOpen) realEstate.OnHomeInfo(changed); };
        // the minimap's vfunc_ugc_5 / vfunc_ugc_6 (uiminimapentity.cpp:1596-1612): UpdateReturn(false) / UpdateReturn(true)
        Action onContract = () => { if (RealEstateOpen) realEstate.OnContracted(); gameMenu?.UpdateHomeMenu(); minimapSide?.UpdateReturn(false); };
        Action onForfeit = () => { gameMenu?.UpdateHomeMenu(); minimapSide?.UpdateReturn(true); };
        Action onResize = () => { if (HomeResizeOpen) homeResize.Refresh(); };
        Action onSell = ToggleRealEstateSell;
        // the open list (uiservice.cpp:759-767) runs at the scene movie's load, after LoadUgcMap gave the owner and plot mode;
        // LoadUgcMap comes before the own FieldAddUser, so the list waits for the local player (_Process). Also refresh the
        // minimap's report button visibility (uiminimapentity.cpp:3467-3470) and an already-open home menu (same-map re-entry
        // loads uihomemenudialog in WorldLoadComplete before LoadUgcMap sets Owner and PlotMode).
        Action onUgcMap = () =>
        {
            homeOpenListPending = true;
            minimapSide?.SetHouse(Ms2.Ui.AddressTable.FieldHouseName(live.CubeMap, ApartmentTexts),
                MinimapController.IsPlotReportable(live.CubeMap?.Owner ?? 0, live.OwnAccountId));
            // the game menu's home entry reads the owner too (UpdateContractAndHomeMenu, uigamemenudialog.cpp:1162-1175): the menu
            // loads after LoadUgcMap in the client, here it is up already with the owner still 0 from the field reset
            gameMenu?.UpdateHomeMenu();
            ApplyTab2HudVisibility();
            if (HomeMenuOpen) HomeMenuEntry.RefreshOnUgcMap(homeMenu);
        };
        live.HomeInfoApplied += onInfo;
        live.HomeContracted += onContract;
        live.HomeForfeited += onForfeit;
        live.HomeResized += onResize;
        live.HomeSellToggled += onSell;
        live.UgcMapHomeSet += onUgcMap;
        BindHomeAccess(live);
        BindMaid(live);
        BindManufacture(live);
        var unbindHousingPoint = BindHousingPoint(live);
        var unbindApartment = BindApartment(live);
        unbindRealEstate = () =>
        {
            unbindHousingPoint();
            unbindApartment();
            live.HomeInfoApplied -= onInfo;
            live.HomeContracted -= onContract;
            live.HomeForfeited -= onForfeit;
            live.HomeResized -= onResize;
            live.HomeSellToggled -= onSell;
            live.UgcMapHomeSet -= onUgcMap;
        };
    }

    void UnbindRealEstate()
    {
        unbindRealEstate?.Invoke();
        unbindRealEstate = null;
        UnbindHomeAccess();
        UnbindMaid();
        UnbindManufacture();
    }

    /// <summary>The game menu's buttons that are not menu rows (GameMenuController.Button).</summary>
    void GameMenuButton(string name)
    {
        if (name == "OnContract") OnGameMenuContract();
        else if (name == "OnCamera") GameMenuToggle(UgcCameraDialogController.DialogId);   // FUN_14193e760
    }

    /// <summary>
    /// OnContract (FUN_14193d450, uigamemenudialog.cpp:2170-2183): with a local player whose home has a plot (MyPC FUN_141527ed0:
    /// a home id and a map or group), ToggleDialog(0x4e76) and SetGroupAndMapId(group +0x24, map +0x20).
    /// </summary>
    void OnGameMenuContract()
    {
        var live = Net.LiveSession.Instance;
        if (live == null || !hudModel.HasLocalPlayer) return;
        if (live.Home.Info is not { HomeExpiry: not 0 } info || (info.Field20 == 0 && info.Field24 == 0)) return;
        ToggleRealEstate(info.Field24, info.Field20);
    }

    /// <summary>ToggleDialog(0x4e76), then SetGroupAndMapId on the open window.</summary>
    void ToggleRealEstate(int group, int mapId)
    {
        if (RealEstateOpen) { realEstate.Close(); return; }
        var live = Net.LiveSession.Instance;
        if (live == null || GuideRefusesOpen("RealEstateDialog")) return;
        if (realEstateMovie != null)
        {
            realEstateMovie.Host.Unload();
            realEstateMovie.QueueFree();
            realEstateMovie = null;
        }
        var tables = hudModel.Tables;
        var c = realEstate = new RealEstateDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            OwnInfo = () => live.Home.Info,
            Maps = live.UgcMaps,
            Plots = () => live.FieldPlots,
            CubeMapId = () => live.FieldId ?? 0,
            Apartment = ApartmentTexts,
            Global = ApartmentTexts != null,
            MapText = id => tables.MapName(id) ?? "",     // CAddressTable::GetText = string table 3 (addresstable.cpp:192-196)
            ItemName = tables.ItemName,
            ItemIcon = id => (slotKinds ??= new Net.ItemKinds(assets.Packs)).IconPath(id),
            Language = () => GameOptions.Language,
            ServerTime = MasteryNow,
            ExtensionNoticeDays = () => tables.UgcHomeExtensionNoticeDate,
            SaleWaitingTime = () => tables.UgcHomeSaleWaitingTime,
            ContractSaleRate = () => live.UgcMapSales.ContractRate,
            ExtensionSaleRate = () => live.UgcMapSales.ExtensionRate,
            AchieveCompleted = id => live.Achieves.Find(id)?.IsCompleted == true,
            AchieveMaxGrade = id => live.Achieves.DataOf(id)?.MaxGrade,
            TaggedTitle = (id, grade, format) => AchieveTextsFor(live.Achieves).TaggedTitle(id, grade, format),
            // uirealestatedialog.cpp:650: ReplaceObjectAndValueWords (expands $item:{1}$ in common 0x7e0 as well as value words)
            Words = ReplaceWords,
            Meso = () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,
            HasMerat = price => hudModel.HasLocalPlayer && hudModel.Player.Merats + hudModel.Player.RedMerat >= price,
            LackMerat = () => SmartPushNotices.ShowLackMeratAsk(),
            ItemCount = id => Ms2.Ui.Items.InventoryCount.ById(live.Items.All, tables.Items, id, 0, live.CharacterId, MasteryNow(), live.OwnItemUsePc()),
            CubeMessage = code => MessageBoxData.CommonByKey(Ms2.Ui.BuildNotice.TextKey(code)) ?? "",
            Checker = homeNameChecker ??= Ms2.Formats.Text.BanTextChecker.FromPacks(assets.Packs, assets.Language),
            UpdateBoxError = text => MessageBoxQueue.Layer?.UpdateErrorMessage(text),
            ToggleSell = ToggleRealEstateSell,
            Send = live.SendTalk,
            OpenModelHouse = OpenModelHouse,
            Report = (ownerId, ownerName, mapId, group) => OpenReport(UserReportData.RealEstate(ownerId, ownerName, mapId, group)),
        };
        c.SetGroupAndMapId(group, mapId);
        var m = realEstateMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (realEstateMovie == m) realEstateMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>ToggleDialog(0x4e82): the plot window's sell button and the talk's ToggleSellUgcMapDialog.</summary>
    void ToggleRealEstateSell()
    {
        if (RealEstateSellOpen) { realEstateSell.Close(); return; }
        var live = Net.LiveSession.Instance;
        if (live == null || GuideRefusesOpen("RealEstateSell")) return;
        if (realEstateSellMovie != null)
        {
            realEstateSellMovie.Host.Unload();
            realEstateSellMovie.QueueFree();
            realEstateSellMovie = null;
        }
        var tables = hudModel.Tables;
        var c = realEstateSell = new RealEstateSellController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            OwnInfo = () => live.Home.Info,
            Maps = live.UgcMaps,
            PlayerName = () => hudModel.HasLocalPlayer ? hudModel.Player.Name : "",
            CubeOwner = () => live.CubeMap?.Owner ?? 0,
            OwnAccountId = () => live.OwnAccountId,
            MapText = id => tables.MapName(id) ?? "",     // CAddressTable::GetText = string table 3 (addresstable.cpp:192-196)
            ItemName = tables.ItemName,
            ServerTime = MasteryNow,
            ContractSaleRate = () => live.UgcMapSales.ContractRate,
            ExtensionSaleRate = () => live.UgcMapSales.ExtensionRate,
            CloseRealEstate = () => { if (RealEstateOpen) realEstate.Close(); },
            Send = live.SendTalk,
        };
        var m = realEstateSellMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (realEstateSellMovie == m) realEstateSellMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>uiservice.cpp:759-762: the game scene's open list takes 0x4f7e in the own house (FUN_1410c3180 is the own account)
    /// in plot mode 3.</summary>
    void OpenHomeResizeOnEntry()
    {
        OpenOxQuizOnEntry();         // the same open list's 0x4f7d (uiservice.cpp:759), before the house's own dialogs
        OpenHousingPointOnEntry();   // the same open list's other branch (plot mode neither 3 nor 2)
        OpenHouseDemolishOnEntry();  // the same open list's 0x4ea1 (uiservice.cpp:736), every field
        var live = Net.LiveSession.Instance;
        if (live == null || HomeResizeOpen || !hudModel.HasLocalPlayer) return;
        if (live.CubeMap is not { PlotMode: 3 } map || map.Owner == 0 || map.Owner != live.OwnAccountId) return;
        if (GuideRefusesOpen("HomeResizeDialog")) return;
        if (homeResizeMovie != null)
        {
            homeResizeMovie.Host.Unload();
            homeResizeMovie.QueueFree();
            homeResizeMovie = null;
        }
        var c = homeResize = new HomeResizeDialogController
        {
            HasPlayer = () => hudModel.HasLocalPlayer,
            Area = () => live.CubeMap?.Area ?? 0,
            Height = () => live.CubeMap?.Height ?? 0,
            Table = HousingExtend,
            FeatureEnabled = hudModel.IsFeatureEnabled,
            GradeCleared = (id, grade) => live.Achieves.IsGradeCleared(id, grade),
            TaggedTitle = (id, grade, format) => AchieveTextsFor(live.Achieves).TaggedTitle(id, grade, format),
            Notice = SystemNoticeText,
            Send = live.SendTalk,
        };
        var m = homeResizeMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (homeResizeMovie == m) homeResizeMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>GetMasteryInteriorTable's extend rows, read once; null when the tables do not open.</summary>
    Ms2.Formats.World.HousingExtendTable HousingExtend()
    {
        if (housingExtendTried) return housingExtend;
        housingExtendTried = true;
        try { housingExtend = new Ms2.Formats.World.HousingExtendTable(assets.Packs); }
        catch (Exception e) { GD.PushWarning($"home resize: the extend tables do not open ({e.Message})"); }
        return housingExtend;
    }
}
