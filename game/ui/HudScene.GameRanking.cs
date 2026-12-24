using System;
using Godot;
using Ms2.Ui.Hud;

namespace Ms2Godot.Ui;

/// <summary>
/// The rankings window 0x4f24 (UIGameRankingDialog): the game menu entry and its key (CUIService::ToggleDialog(0x4f24)), and the
/// ranking buttons of the rank duel and guild windows, which pick the category on the dialog object (SelectCategory(type, 0))
/// before OpenDialog. The client keeps the dialog object after its close, so the controller is made once and its movie loaded per
/// open.
/// </summary>
public partial class HudScene
{
    GameRankingDialogController gameRanking;
    MovieDialog gameRankingMovie;
    Action unwatchGameRanking;

    /// <summary>The rankings window while it is open, for checks.</summary>
    public GameRankingDialogController GameRankingDialog => gameRanking is { IsClosed: false } && gameRankingMovie != null ? gameRanking : null;

    Ms2.Ui.GameRankingClient BindLiveGameRanking()
    {
        if (Ms2Godot.Net.LiveSession.Instance is not { GameRanking: { } cli } live) return null;
        cli.ContentShutdown = () => live.ContentShutdown.IsShutdown(GameRankingDialogController.ShutdownContent);
        cli.RoomLookup = id => hudModel.Tables.DungeonRooms.GetRoom(id) is { } r ? (r.GroupType, (int)r.GearScore) : null;
        cli.FormatTime = unix => Ms2.Ui.MailTexts.DateString(unix, ClientLanguageIndex());
        cli.FormatAttackTime = (m, s) => Ms2.Quest.ClientFormat.Format(hudModel.Tables.Common(0x97e), m, s);
        cli.FormatLastPlayed = unix => Ms2.Ui.GameRankingClient.LastPlayedText(cli.Now() - unix, id => hudModel.Tables.Common(id));
        cli.PvpGradeName = grade => hudModel.Tables.StringTableText(0x2d, grade);
        return cli;
    }

    GameRankingDialogController EnsureGameRanking()
    {
        if (gameRanking != null) return gameRanking;
        var live = Ms2Godot.Net.LiveSession.Instance;
        var cli = BindLiveGameRanking();
        var c = new GameRankingDialogController
        {
            Tables = hudModel.Tables,
            RankingClient = cli,
            ContentShutdown = () => Ms2Godot.Net.LiveSession.Instance?.ContentShutdown.IsShutdown(GameRankingDialogController.ShutdownContent) == true,
            FeatureEnabled = hudModel.IsFeatureEnabled,
            Notice = SystemNoticeText,
            Now = GuildServerTime,
            DateText = unix => Ms2.Ui.MailTexts.DateString(unix, ClientLanguageIndex()),   // FUN_14083bdc0 with GetLanguage()
            GuildName = () => live?.Guilds?.GuildName ?? "",
            ProfileImagePath = (id, key) => Ms2Godot.Net.ProfileImageService.Images.Path(id, key, true),
            ProfileImageExists = key => { var fn = Ms2.Ui.ProfileImages.FileName(key); return fn.Length == 0 || Ms2Godot.Net.ProfileImageService.Images.Exists(fn); },
            GuildMarkPath = (id, key) => Ms2Godot.Net.ProfileImageService.Marks.Path(id, key, ""),
            GuildMarkExists = key => { var fn = Ms2.Ui.GuildMarks.FileName(key); return fn.Length == 0 || Ms2Godot.Net.ProfileImageService.Marks.Exists(fn); },
            ImageVersion = () => Ms2Godot.Net.ProfileImageService.Images.Version + Ms2Godot.Net.ProfileImageService.Marks.Version,
            MemberPopup = (x, y, account, character, name) =>
                EnsurePopupMenu().OpenForRankingMember(x, y, account, character, name, hudModel.HasLocalPlayer ? hudModel.Player : null),
        };
        if (cli != null)
        {
            Action<Ms2.Ui.GameRankingPage> onRows = c.OnRowsDelivered;
            Action onPersonal = c.OnPersonalDelivered;
            Action<Ms2.Ui.GameRankingPage> onSearch = c.OnSearchDelivered;
            cli.RowsArrived += onRows;
            cli.PersonalArrived += onPersonal;
            cli.SearchArrived += onSearch;
            unwatchGameRanking = () =>
            {
                cli.RowsArrived -= onRows;
                cli.PersonalArrived -= onPersonal;
                cli.SearchArrived -= onSearch;
                unwatchGameRanking = null;
            };
        }
        c.ArcadeOpen = id => Ms2Godot.Net.LiveSession.Instance?.IsArcadeOpen(id) == true;
        // GetUgcMapCommendationEvent(1) (uigamerankingdialog.cpp:1117): the GM's UgcMapCommendation event held under key 1
        c.UgcRecommender = () => Ms2Godot.Net.LiveSession.Instance?.UgcCommendations.Get(1) is { } rec
            ? (rec.Name, rec.Account) : null;
        c.HomeVisitRequested += RequestRankingHomeVisit;
        c.Unloaded += () => { gameRankingMovie?.Host.Unload(); gameRankingMovie?.QueueFree(); gameRankingMovie = null; };
        return gameRanking = c;
    }

    /// <summary>Snapshot for <see cref="HomeVisitGate.CanVisit"/> (FUN_1418fd330, uicommon.cpp:384-422).</summary>
    HomeVisitState BuildHomeVisitState()
    {
        var live = Ms2Godot.Net.LiveSession.Instance;
        bool hasLocal = hudModel.HasLocalPlayer && live != null;
        bool inHome = live?.FieldId is int id && HomeOptionHost.FieldIsHome(assets.Packs, id);
        bool plotMode1 = live?.CubeMap.PlotMode == 1;
        bool returnable = live?.FieldId is int fid
            ? Ms2.Formats.World.FieldData.FindById(assets.Packs, fid)?.HomeReturnable ?? true : false;
        return new HomeVisitState(
            HasLocalPlayer: hasLocal,
            OwnCharId: live?.CharacterId ?? 0,
            IsDead: live?.Me.Dead == true,
            InHomeField: inHome,
            IsPlotMode1: plotMode1,
            FieldHomeReturnable: returnable,
            HoldsLift: live?.CubeCraft.Current is { HoldsLift: true },
            CurStateId: live?.OwnCurStateIdNow ?? 0,
            CurSubState: live?.OwnCurSubStateNow ?? -1);
    }

    /// <summary>FUN_1418fd740 (uicommon.cpp:537-614) on the live session: the books it reads by kind and
    /// SendRequestMoveFieldMode2.</summary>
    Ms2.Ui.Hud.HomeVisitMove NewHomeVisitMove() => new()
    {
        HasLocalPlayer = () => hudModel.HasLocalPlayer && Ms2Godot.Net.LiveSession.Instance != null,
        Buddies = CommunityBook(),
        PartyMemberAccount = id => Ms2Godot.Net.LiveSession.Instance?.Party.Find(id)?.User.AccountId,
        Guilds = () => Ms2Godot.Net.LiveSession.Instance?.Guilds,
        ClubMemberAccount = id => ClubOpen && Ms2Godot.Net.LiveSession.Instance is { } l
            ? l.Clubs.FindMember(club.ClubId, id)?.Info.AccountId : null,
        FieldProxy = id => Ms2Godot.Net.LiveSession.Instance?.FieldProxyHome(id),
        Send = (map, plot, apartment, account) =>
        {
            if (hudModel.HasLocalPlayer && Ms2Godot.Net.LiveSession.Instance is { } l) l.PortalAction.SendMode2(map, plot, apartment, account, "");
        },
    };

    /// <summary>
    /// UIGameRankingDialog onMoveHome (uigamerankingdialog.cpp:335-349,1384-1394) -> FUN_1418fd330 + FUN_1418fde20
    /// kind 0x11 -> SendRequestMoveFieldMode2(0, 0, 0, accountId, "") (uicommon.cpp:384-422,593-597,619-630).
    /// </summary>
    void RequestRankingHomeVisit(long account, long character, string name)
    {
        var state = BuildHomeVisitState();
        HomeVisitGate.TryRequestRankingVisit(
            state, account, character, hudModel.ShownName(name),
            code => hudModel.Tables.Common(code),
            msg => SystemText?.ShowMessage(msg, SystemTextController.Warning, 0),
            acc =>
            {
                if (hudModel.HasLocalPlayer && Ms2Godot.Net.LiveSession.Instance is { } l)
                    l.PortalAction.SendMode2(0, 0, 0, acc, "");
            });
    }

    /// <summary>
    /// UIMessenger::vfunc_45 "moveToHome" (uimessenger.cpp:4699-4713): FUN_1418fd330 for the character, then FUN_1418fde20 kind 4
    /// with the account as the box's param; its yes (OnReportConfirm :1329) is FUN_1418fd740 -> SendRequestMoveFieldMode2(0, 0, 0, account, "").
    /// </summary>
    void RequestChatHomeVisit(string name, long account, long character) =>
        HomeVisitGate.TryRequestVisit(
            BuildHomeVisitState(), account, character, 4, hudModel.ShownName(name),
            code => hudModel.Tables.Common(code),
            msg => SystemText?.ShowMessage(msg, SystemTextController.Warning, 0),
            NewHomeVisitMove().Move);

    void UnwatchGameRanking()
    {
        unwatchGameRanking?.Invoke();
        if (Ms2Godot.Net.LiveSession.Instance?.GameRanking is { } cli)
            cli.ResetHudBindings();
    }

    /// <summary>CGameRankingCli::Update (worldservice_1.cpp:9831) + UIGameRankingDialog::vfunc_72 (missing mark refresh).</summary>
    void GameRankingTick()
    {
        var cli = Ms2Godot.Net.LiveSession.Instance?.GameRanking;
        if (cli is { HasPending: true }) cli.Update();
        if (GameRankingDialog != null) gameRanking.Tick();
    }

    /// <summary>CUIService::ToggleDialog(0x4f24).</summary>
    void ToggleGameRanking()
    {
        if (GameRankingDialog != null) { gameRanking.Close(); return; }
        OpenGameRanking(null);
    }

    /// <summary>SelectCategory(type, 0) on the dialog object when a type is given (FUN_140e2dfc0), then OpenDialog(0x4f24): the
    /// can-open test (vfunc_73) and the movie. An open window keeps its category (the client's OpenDialog of an open dialog
    /// does not load it again).</summary>
    void OpenGameRanking(int? type)
    {
        var c = EnsureGameRanking();
        if (type is { } t) c.SelectCategory(t, 0);
        if (GameRankingDialog != null) return;
        if (!c.CanOpen() || GuideRefusesOpen(c.TypeName)) return;
        if (gameRankingMovie != null) { gameRankingMovie.Host.Unload(); gameRankingMovie.QueueFree(); gameRankingMovie = null; }
        gameRankingMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(gameRankingMovie);
    }
}
