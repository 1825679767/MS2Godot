using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// UIHomeInfoDialog (0x4ed8, movie uihomeinfodialog) over <see cref="HomeInfoHost"/>, with its edit dialog UIHomeInfoEditDialog
/// (0x4f79) and the visitors book UIVisitorsBookDialog (0x4ed9). The game scene's entry opens 0x4ed8 (uiservice.cpp:728-730) unless
/// the cube map's plot mode is 3 (FUN_1410c3600(3), cubemapinformationservice_3.cpp:1538); outside a home field its fill closes it at
/// once, so the entry here opens it only in a home field (<see cref="OpenHomeInfoOnEntry"/>). The field unload closes all three
/// (<see cref="CloseClosableDialogs"/>). The home replies reach the open dialog through <see cref="Net.LiveSession.HomeInfoRefreshed"/>;
/// the server's home bank answer opens the bank (OnHomeBank's OpenDialog(0x4e47)).
/// </summary>
public partial class HudScene
{
    HomeInfoDialogController homeInfo;
    MovieDialog homeInfoMovie;
    HomeInfoEditDialogController homeInfoEdit;
    MovieDialog homeInfoEditMovie;
    VisitorsBookDialogController visitorsBook;
    MovieDialog visitorsBookMovie;
    Action unbindHomeInfo;

    bool HomeInfoOpen => homeInfoMovie != null && homeInfo?.IsClosed == false;
    bool HomeInfoEditOpen => homeInfoEditMovie != null && homeInfoEdit?.IsClosed == false;
    bool VisitorsBookOpen => visitorsBookMovie != null && visitorsBook?.IsClosed == false;

    /// <summary>The home replies' redraws, the bank open and the store test of the bank call; undone by <see cref="UnbindHomeInfo"/>.</summary>
    void BindHomeInfo(Net.LiveSession live)
    {
        UnbindHomeInfo();
        Action<Net.LiveSession.HomeInfoRefresh> onRefresh = OnHomeInfoRefresh;
        Action onBank = () =>
        {
            WatchStorage();
            OpenStore();
            if (StoreOpen && store is not ObjectStoreDialogController) store.SetHomeBank();   // GetStoreDialog(0x4e47)->FUN_141b10ba0(1)
        };
        Action onOwnPc = OpenHomeInfoOnEntry;
        live.HomeInfoRefreshed += onRefresh;
        live.HomeBankOpened += onBank;
        live.OwnPcCreated += onOwnPc;
        live.StoreDialogOpen = () => StoreOpen;
        live.BlackMarketDialogOpen = () => BlackMarketOpen;
        BindTalkUiGate(live);
        unbindHomeInfo = () =>
        {
            live.HomeInfoRefreshed -= onRefresh;
            live.HomeBankOpened -= onBank;
            live.OwnPcCreated -= onOwnPc;
            live.StoreDialogOpen = null;
            live.BlackMarketDialogOpen = null;
            UnbindTalkUiGate(live);
        };
    }

    /// <summary>The bag's bank button (UIInventoryDialog::OnClickOpenBank, uiinventorydialog.cpp:1262) over the session; null offline.</summary>
    BagBankCalls BagBank() => Net.LiveSession.Instance is not { } live ? null : new BagBankCalls
    {
        StoreOpen = () => StoreOpen && store is not ObjectStoreDialogController,   // GetStoreDialog(0x4e47)
        CloseStore = () => store.EscapeClose(),
        SecondsLeft = () => live.HomeCooldowns.InventoryBankRefusalSeconds(live.ServerTime),
        Call = () => live.CallHomeBank(Ms2.Ui.HomeConvenient.KindBagBank),
    };

    void UnbindHomeInfo()
    {
        unbindHomeInfo?.Invoke();
        unbindHomeInfo = null;
    }

    /// <summary>GetHomeInfoDialog's update calls of the home replies (scenestategame.cpp, ResponseCube / HomeBank / HomeDoctor).</summary>
    void OnHomeInfoRefresh(Net.LiveSession.HomeInfoRefresh what)
    {
        if (!HomeInfoOpen) return;
        switch (what)
        {
            case Net.LiveSession.HomeInfoRefresh.Address: homeInfo.UpdateAddressText(); break;
            case Net.LiveSession.HomeInfoRefresh.Notice: homeInfo.UpdateNoticeText(); break;
            case Net.LiveSession.HomeInfoRefresh.Score: homeInfo.UpdateScore(); homeInfo.UpdateRecommendButton(); break;
            case Net.LiveSession.HomeInfoRefresh.Balance: homeInfo.UpdateBalance(); break;
            case Net.LiveSession.HomeInfoRefresh.Helpers: homeInfo.UpdateHelpers(); break;
            // OnHomeBank / OnHomeDoctor start only their own button, at the whole cooltime and with no owner test
            case Net.LiveSession.HomeInfoRefresh.BankCooldown: homeInfo.StartBankCooldown((uint)liveHome.HomeCooldowns.BankCooltimeMs); break;
            case Net.LiveSession.HomeInfoRefresh.DoctorCooldown: homeInfo.StartDoctorCooldown((uint)liveHome.HomeCooldowns.DoctorCooltimeMs); break;
        }
    }

    /// <summary>uiservice.cpp:724-730: the game scene's open list waits for WorldService::GetLocalPlayer (worldservice_1.cpp:3140-3144) and takes 0x4ed8 unless the plot mode is 3.</summary>
    void OpenHomeInfoOnEntry()
    {
        if (liveHome == null) return;
        bool hasLocal = hudModel.HasLocalPlayer && liveHome.SelfObjectId >= 0;
        bool inHome = liveHome.FieldId is int id && HomeOptionHost.FieldIsHome(assets.Packs, id);
        if (!HomeInfoDialogController.ShouldOpenOnEntry(hasLocal, inHome, HomeInfoOpen, liveHome.CubeMap?.PlotMode ?? 0)) return;
        OpenHomeInfo();
    }

    void OpenHomeInfo()
    {
        if (GuideRefusesOpen("HomeInfoDialog")) return;
        if (liveHome == null) return;
        if (commonStrings == null) SystemMenuFacts();
        if (homeInfoMovie != null)
        {
            homeInfoMovie.Host.Unload();
            homeInfoMovie.QueueFree();
            homeInfoMovie = null;
        }
        var host = new HomeInfoHost(liveHome, id => HomeOptionHost.FieldIsHome(assets.Packs, id), hudModel.IsFeatureEnabled,
            () => hudModel.HasLocalPlayer,
            () => hudModel.HasLocalPlayer ? hudModel.Player.Mesos : 0,                                    // DAT_143ab2898
            () => hudModel.HasLocalPlayer ? hudModel.Player.Merats + hudModel.Player.RedMerat : 0,       // GetMeratBalance + GetRedMeratBalance
            () => hudModel.Tables.StoreDepositMax,
            id => { if (id == HomeInfoDialogController.EditUiId) OpenHomeInfoEdit(); },
            id => { if (id == HomeInfoDialogController.VisitorsBookUiId) ToggleVisitorsBook(); },
            id => SystemNoticeText(MessageBoxData.Common(id)), LeaveHome, id => hudModel.Tables.MapName(id));
        var c = homeInfo = new HomeInfoDialogController(host)
        {
            Report = (ownerId, ownerName) => OpenReport(UserReportData.RealEstate(ownerId, ownerName, 0, 0)),
        };
        var m = homeInfoMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (homeInfoMovie == m) homeInfoMovie = null;
        };
        uiRoot.AddChild(m);
    }

    /// <summary>OnNoticeModify's CUIService::OpenDialog(0x4f79).</summary>
    void OpenHomeInfoEdit()
    {
        if (HomeInfoEditOpen || liveHome == null) return;
        if (GuideRefusesOpen("HomeInfoEditDialog")) return;
        if (homeInfoEditMovie != null)
        {
            homeInfoEditMovie.Host.Unload();
            homeInfoEditMovie.QueueFree();
            homeInfoEditMovie = null;
        }
        var live = liveHome;
        var c = homeInfoEdit = new HomeInfoEditDialogController
        {
            InfoDialog = () => HomeInfoOpen ? homeInfo : null,
            CubeMap = () => live.CubeMap,
            Language = () => GameOptions.Language,
            Checker = homeNameChecker ??= WindowTables.Checker(assets.Packs, assets.Language),
            Send = live.SendTalk,
        };
        var m = homeInfoEditMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (homeInfoEditMovie == m) homeInfoEditMovie = null;
        };
        uiRoot.AddChild(m);
    }

    Ms2.Formats.Text.BanTextChecker homeNameChecker;

    /// <summary>OnVisitorsBook's CUIService::ToggleDialog(0x4ed9).</summary>
    void ToggleVisitorsBook()
    {
        if (VisitorsBookOpen) { visitorsBook.Close(); return; }
        if (liveHome == null || GuideRefusesOpen("VisitorsBookDialog")) return;
        if (visitorsBookMovie != null)
        {
            visitorsBookMovie.Host.Unload();
            visitorsBookMovie.QueueFree();
            visitorsBookMovie = null;
        }
        var live = liveHome;
        var c = visitorsBook = new VisitorsBookDialogController
        {
            CubeMap = () => live.CubeMap,
            ExpandUrlPrefix = WebBrowser.Service.ExpandUrlPrefix,
            Service = WebBrowser.Service,
            UiScale = () => u > 0 ? 1f / u : 1f,
        };
        // CWebBrowserService::SendNewsNotification(true, browser id)
        c.NewsRequested += (flag, id) => live.SendTalk(new Ms2.Net.Packets.NewsNotificationRequest(flag, id));
        var m = visitorsBookMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        if (WebHost.Pages != null) WebHostNode.Attach(m, VisitorsBookDialogController.BrowserId);
        c.Unloaded += () =>
        {
            m.Host.Unload();
            m.QueueFree();
            if (visitorsBookMovie == m) visitorsBookMovie = null;
        };
        uiRoot.AddChild(m);
    }
}
