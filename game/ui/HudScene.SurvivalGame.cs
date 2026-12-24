using System;
using Ms2.Net.Packets;
using Ms2.Ui;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;

namespace Ms2Godot.Ui;

/// <summary>
/// The Mushking Royale game windows on the manager's events (the restored client's MushkingUI, survivalkilllogdialog.cpp and
/// survivalgameresultdialog.cpp): the game start (Survival 0x13) opens the kill log HUD UISurvivalKillLogDialog (0x4fc5), the kill
/// feed (0x19) and the counts (0x1a, 0x1b) update it, the game finish (0x14) and a field change close it, and the result (0x11)
/// opens UISurvivalGameResultDialog (0x4fc4). Both controllers are kept for the session (the client registers one object of each),
/// so a kill that comes before the HUD's movie waits in it. While the game is on and the local player is in the observer state
/// (SpectateMushtopia 0x11A mode 1, <see cref="OnSpectateMushtopia"/>), the watch HUD UISurvivalObserverDialog (0x4fc6) is open
/// (survivalobserverdialog.cpp). The storm bar UIStormBar (0x4fc7, stormbar.cpp) opens and closes with the kill log and follows the
/// storm manager's zones (SurvivalEvent 0x116); the storm's field effects and minimap markers are HudScene.SurvivalStorm.cs's.
/// </summary>
public partial class HudScene
{
    SurvivalKillLogDialogController survivalKillLog;
    MovieDialog survivalKillLogMovie;
    SurvivalGameResultDialogController survivalResult;
    MovieDialog survivalResultMovie;
    SurvivalObserverDialogController survivalObserver;
    MovieDialog survivalObserverMovie;
    long survivalObserverTarget;      // the watched character id the observer HUD names
    Action unwatchSurvivalGame;
    MapleSurvivalManager survivalObserverOwner;
    StormBarController stormBar;
    MovieDialog stormBarMovie;

    /// <summary>The kill log while open, for checks.</summary>
    public SurvivalKillLogDialogController SurvivalKillLog => survivalKillLog is { IsClosed: false } && survivalKillLogMovie != null ? survivalKillLog : null;
    /// <summary>The result window while open, for checks.</summary>
    public SurvivalGameResultDialogController SurvivalResult => survivalResult is { IsClosed: false } && survivalResultMovie != null ? survivalResult : null;
    /// <summary>The storm bar while open, for checks.</summary>
    public StormBarController StormBar => stormBar is { IsClosed: false } && stormBarMovie != null ? stormBar : null;
    /// <summary>The observer HUD while open, for checks.</summary>
    public SurvivalObserverDialogController SurvivalObserver => survivalObserver is { IsOpen: true } && survivalObserverMovie != null ? survivalObserver : null;

    void WatchSurvivalGame(MapleSurvivalManager m)
    {
        UnwatchSurvivalGame();
        Action onResult = OnSurvivalResult;
        Action onStart = OnSurvivalGameStart;
        Action<bool> onFinish = OnSurvivalGameFinish;
        Action onWinner = () => ObserveSurvivalWinner(m);
        Action<SurvivalKill> onKill = k => EnsureSurvivalKillLog(m).AddKill(k);
        Action onOwnKills = () => SurvivalKillLog?.RefreshStatus();
        Action<bool> onCounts = _ => SurvivalKillLog?.RefreshStatus();
        Action onZones = () => EnsureStormBar().OnZones(m.Storm);
        Action<int> onCountdown = n => EnsureStormBar().SetCountdown(n);
        m.ResultReceived += onResult;
        m.GameStarted += onStart;
        m.GameFinished += onFinish;
        m.WinnerObserved += onWinner;
        m.Killed += onKill;
        m.OwnKillsChanged += onOwnKills;
        m.AliveCountsChanged += onCounts;
        m.Storm.ZonesChanged += onZones;
        m.Storm.Countdown += onCountdown;
        WatchSurvivalStormFx(m.Storm.Fx);
        unwatchSurvivalGame = () =>
        {
            m.ResultReceived -= onResult;
            m.GameStarted -= onStart;
            m.GameFinished -= onFinish;
            m.WinnerObserved -= onWinner;
            m.Killed -= onKill;
            m.OwnKillsChanged -= onOwnKills;
            m.AliveCountsChanged -= onCounts;
            m.Storm.ZonesChanged -= onZones;
            m.Storm.Countdown -= onCountdown;
            UnwatchSurvivalStormFx(m.Storm.Fx);
            DropSurvivalMovie(ref survivalKillLogMovie);
            DropSurvivalMovie(ref stormBarMovie);
            survivalResult?.RestoreHud();      // a result window dropped without its close keeps nothing hidden
            DropSurvivalMovie(ref survivalResultMovie);
            DropSurvivalMovie(ref survivalObserverMovie);
            survivalKillLog = null;
            survivalResult = null;
            survivalObserver = null;
            stormBar = null;
        };
    }

    /// <summary>ObserveWinner (global @0x140583050): the observer camera looks at the winner the player is or watches.</summary>
    void ObserveSurvivalWinner(MapleSurvivalManager m)
    {
        if (player == null || !IsInstanceValid(player)) return;
        long winner = m.WinnerToObserve(player.DeadFlag || player.State == Player.MoveState.Dead,
            stateObserver.Active ? stateObserver.TargetId : null);
        if (winner != 0 && Net.LiveSession.Instance?.FieldObjectOfCharacter(winner) is int objectId)
            (field ?? FindField(this))?.TriggerCamera?.EnterLocal(StateObserverController.PendingCameraId, objectId, true);
    }

    void UnwatchSurvivalGame()
    {
        unwatchSurvivalGame?.Invoke();
        unwatchSurvivalGame = null;
    }

    static void DropSurvivalMovie(ref MovieDialog m)
    {
        if (m == null) return;
        m.Host.Unload();
        m.QueueFree();
        m = null;
    }

    int? SurvivalFieldId => Net.LiveSession.Instance?.FieldId;

    /// <summary>The kill log's C++ side over the manager, made once (RegisterGameDialogs).</summary>
    SurvivalKillLogDialogController EnsureSurvivalKillLog(MapleSurvivalManager m)
    {
        if (survivalKillLog != null && survivalKillLog.Survival == m) return survivalKillLog;
        DropSurvivalMovie(ref survivalKillLogMovie);
        var c = survivalKillLog = new SurvivalKillLogDialogController(m)
        {
            ChatLine = (text, kind) => { if (!string.IsNullOrEmpty(text)) ChatLog.AddSystemLine(text, kind); },
            Sound = key => FieldAudio.Instance?.PlayUi(key),
            Common = id => hudModel?.Tables?.Common(id) ?? "",
            MyName = () => hudModel?.HasLocalPlayer == true ? hudModel.Player.Name : null,
            CharacterIdByName = SurvivalCharacterIdByName,
            Gms2 = m.Gms2,
            NowMs = () => (long)Godot.Time.GetTicksMsec(),
            ObserverCount = () => Net.LiveSession.Instance?.ObserversOf(m.LocalCharacterId()) ?? 0,
            NpcName = id => hudModel?.Tables?.NpcNameWithTitle(id) ?? "",
            SkillName = id => hudModel?.Tables?.SkillName((uint)id) ?? "",
            EffectName = id => hudModel?.Tables?.AdditionalDescription((uint)id, 1, "name") ?? "",
        };
        c.Unloaded += () => { if (survivalKillLog == c) DropSurvivalMovie(ref survivalKillLogMovie); };
        return c;
    }

    /// <summary>WorldService::FindProxyObjectByName(name)->GetCharacterId(): a player of the field by name, 0 when none.</summary>
    static long SurvivalCharacterIdByName(string name)
    {
        if (string.IsNullOrEmpty(name) || Net.LiveSession.Instance is not { } live) return 0;
        foreach (var u in live.FieldUsers())
            if (u.Name == name) return u.CharacterId;
        return 0;
    }

    /// <summary>OpenDialog(0x4fc5) when it is not open.</summary>
    void OpenSurvivalKillLog(SurvivalKillLogDialogController c)
    {
        if (!c.IsClosed && survivalKillLogMovie != null) return;
        DropSurvivalMovie(ref survivalKillLogMovie);
        survivalKillLogMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(survivalKillLogMovie);
    }

    /// <summary>KillLog_OnGameStart (mode 0x13, survivalkilllogdialog.cpp:280-298): the HUD opens on the current field, the killer is
    /// cleared, the play info shown and the counts refreshed; then the storm bar opens when it is not open.</summary>
    void OnSurvivalGameStart()
    {
        var c = EnsureSurvivalKillLog(Survival);
        c.FieldId = SurvivalFieldId ?? 0;
        OpenSurvivalKillLog(c);
        c.OnGameStart();
        survivalResult?.OnGameStart();
        if (StormBar == null) OpenStormBar(EnsureStormBar());
    }

    /// <summary>The storm bar's C++ side, made once (RegisterGameDialogs, survivalgameresultdialog.cpp:354).</summary>
    StormBarController EnsureStormBar()
    {
        if (stormBar != null) return stormBar;
        var c = stormBar = new StormBarController
        {
            FieldId = () => SurvivalFieldId,
            PlayerPosition = StormBarPlayerPosition,
            CloseGameHud = CloseSurvivalGameHud,
        };
        c.Unloaded += () => { if (stormBar == c) DropSurvivalMovie(ref stormBarMovie); };
        return c;
    }

    /// <summary>The local player's position in the client's space (x, y on the ground, z up), null when there is none.</summary>
    System.Numerics.Vector3? StormBarPlayerPosition()
    {
        if (player == null || !IsInstanceValid(player)) return null;
        var g = player.GlobalPosition;
        return new System.Numerics.Vector3(g.X, -g.Z, g.Y);
    }

    /// <summary>OpenDialog(0x4fc7) and its vfunc_65 (the field kept).</summary>
    void OpenStormBar(StormBarController c)
    {
        c.OnOpen();
        DropSurvivalMovie(ref stormBarMovie);
        stormBarMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(stormBarMovie);
    }

    /// <summary>Observer_OnGameFinish (mode 0x14, survivalobserverdialog.cpp:204-214): CloseGameHud, then the open observer HUD's
    /// OnGameFinish (the leave timer and the finish text).</summary>
    void OnSurvivalGameFinish(bool localIn)
    {
        CloseSurvivalGameHud();
        survivalObserver?.OnGameFinish(localIn);
        EnsureSurvivalResult(Survival).OnGameFinish(localIn);   // the global client's finish line
    }

    /// <summary>UISurvivalKillLogDialog::CloseGameHud (survivalkilllogdialog.cpp:68-78): the game is off, the kill log and the storm
    /// bar close when open.</summary>
    void CloseSurvivalGameHud()
    {
        survivalKillLog?.EndGame();
        if (SurvivalKillLog is { } open) open.Close();
        if (StormBar is { } bar) bar.Close();
    }

    /// <summary>UISurvivalKillLogDialog::vfunc_72 each frame (survivalkilllogdialog.cpp:153-172): a field other than the one the HUD
    /// opened on closes the game HUD; while the game is on, the local player in the observer state opens the observer HUD. Then the
    /// observer HUD's own vfunc_72 (survivalobserverdialog.cpp:139-156). The storm bar's vfunc_72 runs first (stormbar.cpp:122-145);
    /// it allocates only when its shown values change.</summary>
    void SurvivalGameTick()
    {
        StormBar?.Tick();
        SurvivalResult?.Tick();
        if (survivalKillLog == null) return;
        if (SurvivalKillLog is { } log)
        {
            log.Tick();
            if (SurvivalFieldId is not int fid || fid != survivalKillLog.FieldId) CloseSurvivalGameHud();
            else if (survivalKillLog.InGame && SurvivalLocalObserving() && survivalObserver is not { IsOpen: true }) OpenSurvivalObserver();
        }
        if (survivalObserver is not { IsOpen: true } o) return;
        o.Tick();
        if (o.IsOpen) SurvivalObserverFollowTarget(o);
    }

    /// <summary>PCBase::GetCurStateId() == 0x3f for the local player.</summary>
    bool SurvivalLocalObserving() => player != null && IsInstanceValid(player) && player.State == Player.MoveState.Observer;

    /// <summary>OpenDialog(0x4fc6) and its vfunc_65: named after the local player's killer (the result window's watch target).</summary>
    void OpenSurvivalObserver()
    {
        var c = EnsureSurvivalObserver(Survival);
        c.OnOpen(survivalKillLog?.KillerName ?? "");
        survivalObserverTarget = survivalKillLog?.KillerId ?? 0;
        DropSurvivalMovie(ref survivalObserverMovie);
        survivalObserverMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
        uiRoot.AddChild(survivalObserverMovie);
    }

    /// <summary>The observer HUD names the player actually watched: the restore keeps the killer's name after a switch (Space, the
    /// server's pick or the kill follow), which shows the wrong player, so a target change renames it (ChangePlayerName, GMS
    /// 0x89cb90). The lookup runs only on a change.</summary>
    void SurvivalObserverFollowTarget(SurvivalObserverDialogController o)
    {
        if (!stateObserver.Active || stateObserver.TargetId == survivalObserverTarget) return;
        survivalObserverTarget = stateObserver.TargetId;
        string name = SurvivalNameOfCharacter(survivalObserverTarget);
        if (name.Length != 0) o.ChangePlayerName(name);
    }

    /// <summary>The field player's name of a character id, "" when none.</summary>
    static string SurvivalNameOfCharacter(long characterId)
    {
        if (characterId == 0 || Net.LiveSession.Instance is not { } live) return "";
        foreach (var u in live.FieldUsers())
            if (u.CharacterId == characterId) return u.Name ?? "";
        return "";
    }

    /// <summary>CPartyManager::FUN_141631dd0: a member with a proxy on this field that is not dead.</summary>
    bool SurvivalPartyMemberAlive()
    {
        if (partyBook is not { } book || Net.LiveSession.Instance is not { } live) return false;
        foreach (var p in book.Members)
            if (live.PlayerProxy(p.CharacterId) is { IsDead: false }) return true;
        return false;
    }

    /// <summary>Global GetWinnerNames (@0x1405824a0).</summary>
    static string SurvivalWinnerNames(MapleSurvivalManager m)
    {
        string names = "";
        for (int i = 0; i < m.FinishList.Count; i++)
            if (SurvivalNameOfCharacter(m.FinishList[i]) is { Length: > 0 } name) names = names.Length == 0 ? name : names + ", " + name;
        return names;
    }

    /// <summary>A client constant of the survival content, or the client's own default.</summary>
    int SurvivalConstant(string key, int def) => (slotConstants ??= Ms2.Ui.FeatureElements.Constants(assets.Packs)).Int(key, def);

    /// <summary>The result window's area effect; null puts back the field's own (the original clears it, which would also drop an effect
    /// the map itself set).</summary>
    void SetSurvivalAreaEffect(string effect)
    {
        if ((field ?? FindField(this)) is not { } f) return;
        f.ApplyAreaEffect(effect ?? Net.LiveSession.Instance?.FieldEffectEvents.AreaEffect(SurvivalFieldId ?? 0, f.MapEffectId) ?? f.MapEffectId);
    }

    SurvivalObserverDialogController EnsureSurvivalObserver(MapleSurvivalManager m)
    {
        if (survivalObserver != null && survivalObserverOwner == m) return survivalObserver;
        DropSurvivalMovie(ref survivalObserverMovie);
        survivalObserverOwner = m;
        var c = survivalObserver = new SurvivalObserverDialogController
        {
            CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
            Notice = text => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, 1, true); },
            // vfunc_13 (survivalobserverdialog.cpp:79-92): a type 1 box; its OK (button 0) runs the exit.
            AskExit = (text, ok) => MessageBoxQueue.ShowWithCallback(text, 1, (button, _) => { if (button == 0) ok(); return true; }),
            // OnExitBox (survivalobserverdialog.cpp:94-105): SpectateMushtopia u8 3, then RequestMoveField u8 1.
            Stop = () => Net.LiveSession.Instance?.SendMinigame(new SpectateMushtopiaStop()),
            Leave = () => Net.LiveSession.Instance?.SendTalk(new RequestMoveFieldLeave()),
            NowMs = () => (long)Godot.Time.GetTicksMsec(),
            Gms2 = m.Gms2,
            SquadField = () => CurrentFieldMapType() == 16,
            PartyMemberAlive = SurvivalPartyMemberAlive,
            WinnerNames = () => SurvivalWinnerNames(m),
            LeaveWaitMs = () => SurvivalConstant("SurvivalLeaveFieldWaitingTime", SurvivalObserverDialogController.DefaultLeaveWaitMs),
            FieldId = () => SurvivalFieldId ?? 0,
            Observing = SurvivalLocalObserving,
            // the flag the client keeps at GMS 0x4ab450 is most likely the squad mode; read here as the party's squad registration
            SquadGame = () => partyBook?.SurvivalSquadRegistered == true,
        };
        c.Unloaded += () => { if (survivalObserver == c) DropSurvivalMovie(ref survivalObserverMovie); };
        return c;
    }

    /// <summary>Result_Show / UISurvivalGameResultDialog::OnShow (mode 0x11, survivalgameresultdialog.cpp:336-359): an open revival
    /// window closes, the window opens if it is not open, keeps the field and fills.</summary>
    void OnSurvivalResult()
    {
        if (RevivalOpen) revival.Close();
        var c = EnsureSurvivalResult(Survival);
        if (c.IsClosed || survivalResultMovie == null)
        {
            DropSurvivalMovie(ref survivalResultMovie);
            survivalResultMovie = new MovieDialog(assets, c, hudModel, ScreenMode.PixelSize(GetWindow()));
            uiRoot.AddChild(survivalResultMovie);
        }
        c.Show();
    }

    SurvivalGameResultDialogController EnsureSurvivalResult(MapleSurvivalManager m)
    {
        if (survivalResult != null && survivalResult.Survival == m) return survivalResult;
        DropSurvivalMovie(ref survivalResultMovie);
        var c = survivalResult = new SurvivalGameResultDialogController(m)
        {
            CommonByKey = key => hudModel?.Tables?.Common(key) ?? "",
            Notice = text => { if (!string.IsNullOrEmpty(text)) ChatLog.ShowSystemNotice?.Invoke(text, 1, true); },
            Table = () => hudModel?.Tables?.MapleSurvival,
            FeatureEnabled = id => hudModel?.IsFeatureEnabled(id) == true,
            ObserverShutdown = () => Net.LiveSession.Instance?.EventStates.IsEnabled("ShutdownSurvivalObserver") == true,
            Gms2 = m.Gms2,
            ShutdownNotice = () => SystemNoticeText(hudModel?.Tables?.Common(SurvivalGameResultDialogController.ShutdownNoticeKey), 1, true),
            SquadField = () => CurrentFieldMapType() == 16,
            PartyMemberAlive = SurvivalPartyMemberAlive,
            WinnerNames = () => SurvivalWinnerNames(m),
            NowMs = () => (long)Godot.Time.GetTicksMsec(),
            OwnDead = () => player != null && IsInstanceValid(player) && (player.DeadFlag || player.State == Player.MoveState.Dead),
            TopNRanking = () => SurvivalConstant("MapleSurvivalTopNRanking", SurvivalGameResultDialogController.TopN),
            ShowDelayMs = () => SurvivalConstant("MapleSurvivalResultDialogDelayTime", SurvivalGameResultDialogController.DefaultDelayMs),
            ShowWindow = show => { if (survivalResultMovie != null && IsInstanceValid(survivalResultMovie)) survivalResultMovie.Visible = show; },
            AreaEffect = SetSurvivalAreaEffect,
            HideDamageEffect = () => ObserveDamageEffect(false),
            HasLocalPlayer = () => hudModel?.HasLocalPlayer == true,
            FieldId = () => SurvivalFieldId ?? 0,
            KillerId = () => survivalKillLog?.KillerId ?? 0,
            HidePlayInfo = () => survivalKillLog?.SetVisiblePlayInfo(false),
            // OnWatch (survivalgameresultdialog.cpp:191-194): SpectateMushtopia u8 0 + the killer kept by the kill log.
            Watch = id => Net.LiveSession.Instance?.SendMinigame(new SpectateMushtopiaWatch(id)),
            // vfunc_67 (survivalgameresultdialog.cpp:202-215): RequestMoveField u8 1.
            Leave = () => Net.LiveSession.Instance?.SendTalk(new RequestMoveFieldLeave()),
            // slot 8 (GMS 0x899ef0) / vfunc_67 (0x899f60): the main player info (hide reason 8), the game menu and the quest guide
            ShowHud = show =>
            {
                playerInfo?.SetHideReason(StateObserverController.MainPlayerInfoHideMask, show);
                if (gameMenuMovie != null && IsInstanceValid(gameMenuMovie)) gameMenuMovie.Visible = show;
                if (questGuide != null && IsInstanceValid(questGuide)) questGuide.Visible = show;
            },
            // chosen here: the trigger timer (0x4e95) countdown under the result header
            CountdownShown = () => triggerTimerMovie != null && IsInstanceValid(triggerTimerMovie) && triggerTimer is { IsClosed: false }
                && triggerTimerMovie.Visible,
            ShowCountdown = show =>
            {
                if (triggerTimerMovie != null && IsInstanceValid(triggerTimerMovie)) triggerTimerMovie.Visible = show;
            },
        };
        c.Unloaded += () => { if (survivalResult == c) DropSurvivalMovie(ref survivalResultMovie); };
        return c;
    }
}
