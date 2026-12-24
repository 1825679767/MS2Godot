using Ms2.Quest;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISurvivalObserverDialog (the restored client's survivalobserverdialog.cpp, ported from the GMS 2019 client 0x89c720-0x89ce20;
/// UI id 0x4fc6, type name "SurvivalObserverDialog", movie uisurvivalobserverdialog): the Mushking Royale watch HUD. The kill log's
/// tick opens it while the game is on and the local player is in the observer state 0x3f (survivalkilllogdialog.cpp:168-171). It
/// names the watched player, asks on Esc before it stops watching and leaves the field, and after the game finish (Survival mode
/// 0x14) leaves the field on a timer. It closes when the local player leaves the observer state or the field.
/// </summary>
public sealed class SurvivalObserverDialogController : UiController
{
    public override string Movie => "uisurvivalobserverdialog";
    /// <summary>The movie's own method (SurvivalObserverDialog adds changePlayerName).</summary>
    protected override string EntityMethod => "changePlayerName";
    public override string TypeName => Name;                 // GetTypeName (GMS 0x89c720)
    public const string Name = "SurvivalObserverDialog";
    public const int UiId = 0x4fc6;

    /// <summary>The leave timer after the game finish (GMS constants +0xb5fc; the restore's kLeaveDelayMs, 10 s assumed).</summary>
    public const long LeaveDelayMs = 10000;

    public const string ExitKey = "s_maple_survival_ui_observer_exit", SquadFinishKey = "s_maple_survival_squad_finish_observer",
        FinishKey = "s_maple_survival_finish_observer";

    /// <summary>The ctor's flag 1: not closed by CloseAllDialogs (the observer state's enter closes the others).</summary>
    public override bool NotClosable => true;

    /// <summary>GetStringCommonByKey.</summary>
    public Func<string, string> CommonByKey = _ => "";
    /// <summary>ShowSystemNotice(text, 1, 1).</summary>
    public Action<string> Notice = _ => { };
    /// <summary>A message box of type 1 with the text; the action runs on its OK (button 0).</summary>
    public Action<string, Action> AskExit = (_, _) => { };
    /// <summary>SpectateMushtopia u8 3 (stop watching).</summary>
    public Action Stop = () => { };
    /// <summary>RequestMoveField u8 1 (leave the field).</summary>
    public Action Leave = () => { };
    /// <summary>GetTickCount in ms.</summary>
    public Func<long> NowMs = () => 0;
    /// <summary>WorldService::GetFieldId.</summary>
    public Func<int> FieldId = () => 0;
    /// <summary>The local player is in the observer state (PCBase::GetCurStateId == 0x3f).</summary>
    public Func<bool> Observing = () => false;
    /// <summary>The game is a squad game: GMS 0x89ccc0 tests the flag at 0x4ab450, most likely the team mode (the squad text exists
    /// only under feature SurvivalContentsTeam). The HUD reads the party's squad registration (Party flag29,
    /// IsSurvivalSquadRegistered); GMS's own read of 0x4ab450 is the inference.</summary>
    public Func<bool> SquadGame = () => false;

    /// <summary>The session speaks the global client's protocol: its observer window's own rules hold.</summary>
    public Func<bool> Gms2 = () => false;
    /// <summary>The own field is the squad field (map type 16), which is the global window's squad test.</summary>
    public Func<bool> SquadField = () => false;
    /// <summary>A party member is still in the game on this field (CPartyManager::FUN_141631dd0).</summary>
    public Func<bool> PartyMemberAlive = () => true;
    /// <summary>The winners' names joined by ", " (global GetWinnerNames @0x1405824a0).</summary>
    public Func<string> WinnerNames = () => "";
    /// <summary>SurvivalLeaveFieldWaitingTime (ms), the global window's wait before the leave, and its default.</summary>
    public Func<int> LeaveWaitMs = () => DefaultLeaveWaitMs;
    public const int DefaultLeaveWaitMs = 5000;

    string name = "", message = "";        // m_strName, m_strMessage
    long leaveAt;                          // m_dwLeaveAt (0: off)
    int fieldId;                           // m_nFieldId
    bool open;                             // !vfunc_55: open from OpenDialog on, before the movie is loaded too

    /// <summary>Opened and not closed since, for checks.</summary>
    public bool IsOpen => open;

    bool Loaded => Host?.Entity != null;

    /// <summary>The watched player's name, for checks.</summary>
    public string PlayerName => name;
    /// <summary>The game message, for checks.</summary>
    public string GameMessage => message;
    /// <summary>The leave timer is running, for checks.</summary>
    public bool LeaveTimerOn => leaveAt != 0;

    /// <summary>vfunc_65, the open: the field kept, the timer and the message cleared, and the watched name set (the restore passes
    /// the local player's last killer, the result window's watch target).</summary>
    public void OnOpen(string watched)
    {
        open = true;
        fieldId = FieldId();
        leaveAt = 0;
        message = "";
        ChangePlayerName(watched);
    }

    /// <summary>OnLoadComplete (GMS 0x89cb10): initData(name), then the kept message.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (!Loaded) return;
        Host.Invoke(Host.Entity, "initData", ShownName(name));
        if (message.Length != 0) Host.Invoke(Host.Entity, "setGameMessage", message);
    }

    /// <summary>vfunc_67 (GMS 0x89c760): the leave timer off, then the close.</summary>
    public override void Close()
    {
        leaveAt = 0;
        open = false;
        base.Close();
    }

    /// <summary>vfunc_13 (GMS 0x89c9e0): Esc while open asks with s_maple_survival_ui_observer_exit; its OK stops the watch and
    /// leaves the field (GMS 0x89c830). The flag 1 keeps the base from closing the window.</summary>
    public override bool EscapeKey()
    {
        if (!open) return false;
        AskExit(CommonByKey(ExitKey), ExitConfirmed);
        return true;
    }

    void ExitConfirmed()
    {
        Stop();
        Leave();
    }

    /// <summary>vfunc_72 (GMS 0x89c9a0): the due leave timer leaves the field; a field change or the local player out of the observer
    /// state closes the window.</summary>
    public void Tick()
    {
        if (!open) return;
        if (leaveAt != 0 && NowMs() - leaveAt >= 0)
        {
            leaveAt = 0;
            Leave();
        }
        // global StartSquadLeaveTimer: nobody of the squad is left to watch
        if (leaveAt == 0 && Loaded && Gms2() && SquadField() && !PartyMemberAlive()) leaveAt = Math.Max(1, NowMs() + LeaveWaitMs());
        if (FieldId() != fieldId || !Observing()) Close();
    }

    /// <summary>Streamer mode switched: the watched player's name again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) ChangePlayerName(name);
    }

    /// <summary>ChangePlayerName (GMS 0x89cb90): kept, then "changePlayerName".</summary>
    public void ChangePlayerName(string watched)
    {
        name = watched ?? "";
        if (Loaded) Host.Invoke(Host.Entity, "changePlayerName", ShownName(name));
    }

    /// <summary>SetGameMessage (GMS 0x89cc30): kept, then "setGameMessage".</summary>
    public void SetGameMessage(string text)
    {
        message = text ?? "";
        if (Loaded) Host.Invoke(Host.Entity, "setGameMessage", message);
    }

    /// <summary>
    /// OnGameFinish (GMS 0x89ccc0, Observer_OnGameFinish on mode 0x14): while open the leave timer starts. In a squad game (the
    /// GMS flag 0x4ab450, <see cref="SquadGame"/>) a watcher in the finish list gets s_maple_survival_squad_finish_observer
    /// ("{0} wins!") in the window; otherwise, or when the data has no squad text (KMS), the notice
    /// s_maple_survival_finish_observer ("{0} is the last Mapler standing!..."). The local id in the list alone does not pick the
    /// squad text: the end packet lists the fallen too. Chosen here: {0} is the watched player's name (<see cref="PlayerName"/>),
    /// the last one standing when the game ends; the restore passes the texts unformatted (survivalobserverdialog.cpp:188-199).
    /// </summary>
    public void OnGameFinish(bool localIn)
    {
        if (!open) return;
        if (Gms2())
        {
            // global: the winners are named; a squad reads only its own win
            leaveAt = Math.Max(1, NowMs() + LeaveWaitMs());
            if (!SquadField()) Notice(ClientFormat.Format(CommonByKey(FinishKey) ?? "", WinnerNames()));
            else if (localIn) SetGameMessage(ClientFormat.Format(CommonByKey(SquadFinishKey) ?? "", WinnerNames()));
            return;
        }
        leaveAt = NowMs() + LeaveDelayMs;
        if (leaveAt == 0) leaveAt = 1;
        var squad = localIn && SquadGame() ? CommonByKey(SquadFinishKey) ?? "" : "";
        if (squad.Length == 0) Notice(ClientFormat.Format(CommonByKey(FinishKey) ?? "", ShownName(name)));
        else SetGameMessage(ClientFormat.Format(squad, ShownName(name)));
    }
}
