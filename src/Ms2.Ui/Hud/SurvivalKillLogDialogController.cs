using Ms2.Net.Packets;
using Ms2.Quest;
using Ms2.Ui.Skills;

namespace Ms2.Ui.Hud;

/// <summary>
/// UISurvivalKillLogDialog (the restored client's survivalkilllogdialog.cpp, ported from the GMS 2019 client 0x89bbb0-0x89c580; UI
/// id 0x4fc5, type name "SurvivalKillLogDialog", movie uisurvivalkilllogdialog): the Mushking Royale game HUD, opened by the game
/// start (Survival mode 0x13, MushkingUI::KillLog_OnGameStart) and closed by the game finish (0x14) or a field change. It lists the
/// kill feed (mode 0x19, AddKill) and shows the manager's counts (modes 0x1a and 0x1b, RefreshStatus). A kill of the local player
/// keeps the killer's name and character id (s_killerName / s_killerId) for the result window's watch button and the observer HUD.
/// </summary>
public sealed class SurvivalKillLogDialogController : UiController
{
    public SurvivalKillLogDialogController(MapleSurvivalManager survival) => Survival = survival ?? new MapleSurvivalManager();

    public override string Movie => "uisurvivalkilllogdialog";
    /// <summary>The movie's own method (SurvivalKillLogDialog adds setStatus).</summary>
    protected override string EntityMethod => "setStatus";
    public override string TypeName => Name;
    public const string Name = "SurvivalKillLogDialog";
    public const int UiId = 0x4fc5;

    /// <summary>The kill texts and sounds the restore uses for the own kill and death (the GMS string ids are not in the KMS table):
    /// FormatStringId 0x973 (kill, with the victim) and 0x972 (death, with the killer), chat kind 0x14.</summary>
    public const int KillText = PvPKillLogController.KillLogKillText, DieText = PvPKillLogController.KillLogDieText, ChatKind = PvPKillLogController.ChatKind;
    public const string KillSound = PvPKillLogController.KillSound, KillPlayerSound = PvPKillLogController.KillPlayerSound;

    public MapleSurvivalManager Survival { get; }

    /// <summary>The game HUD is not closed by CloseAllDialogs (the restore's ctor flags); the game finish and a field change close it.</summary>
    public override bool NotClosable => true;

    /// <summary>FUN_1412751b0(msg, 0x14): a chat line of the kind.</summary>
    public Action<string, int> ChatLine = (_, _) => { };
    /// <summary>PlaySystemSound(name, "").</summary>
    public Action<string> Sound = _ => { };
    /// <summary>The common string of an id (FormatStringId's table text).</summary>
    public Func<int, string> Common = _ => "";
    /// <summary>The local player's name (vfunc_77), or null when there is no local player.</summary>
    public Func<string> MyName = () => null;
    /// <summary>WorldService::FindProxyObjectByName(name)->GetCharacterId(), 0 when no field player has the name.</summary>
    public Func<string, long> CharacterIdByName = _ => 0;

    /// <summary>The session speaks the global client's protocol: its kill log's own rules hold.</summary>
    public Func<bool> Gms2 = () => false;
    /// <summary>GetTickCount in ms.</summary>
    public Func<long> NowMs = () => 0;
    /// <summary>The players of the field who watch the local player.</summary>
    public Func<int> ObserverCount = () => 0;
    /// <summary>An npc's name with its title, a skill's name and an additional effect's name (of its level 1).</summary>
    public Func<int, string> NpcName = _ => "", SkillName = _ => "", EffectName = _ => "";
    /// <summary>The global client's chat kind of the own kill and death lines, and its observer count's period (ms).</summary>
    public const int Gms2ChatKind = 0xe, ObserverCountMs = 1000;

    string pendingWeapon = "";
    int observers;                                   // the last count the movie got
    long countAt;                                    // the count timer's next due time (0: at once)

    string pendingKiller = "", pendingVictim = "";   // m_strPendKiller / m_strPendVictim
    bool playInfo = true;                            // m_bPlayInfo

    /// <summary>s_killerId: the character id of the player who killed the local player (0: none, or not found).</summary>
    public long KillerId { get; private set; }
    /// <summary>s_killerName.</summary>
    public string KillerName { get; private set; } = "";
    /// <summary>s_bInGame: set by the game start.</summary>
    public bool InGame { get; private set; }
    /// <summary>m_bPlayInfo, for checks.</summary>
    public bool PlayInfoVisible => playInfo;
    /// <summary>The field the HUD opened on (vfunc_65 keeps WorldService::GetFieldId).</summary>
    public int FieldId { get; set; }

    /// <summary>vfunc_43 (GMS 0x89bce0): UIDialog's, then the entity docked at (3, 0x3c, 0).</summary>
    public override void Layout(double stageW, double stageH)
    {
        base.Layout(stageW, stageH);
        if (Host?.Entity != null) Host.Align(Host.Entity, 3, 0x3c, Gms2() ? (int)Math.Ceiling(stageH) / 2 : 0);
    }

    /// <summary>OnLoadComplete (GMS 0x89c580): the kill that came before the movie, RefreshStatus, and the play info hidden when
    /// it was turned off before the load.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        if (Host?.Entity == null) return;
        observers = 0;
        countAt = 0;
        if (Gms2() ? pendingKiller.Length != 0 && pendingVictim.Length != 0 : pendingKiller.Length != 0 || pendingVictim.Length != 0)
        {
            string k = pendingKiller, v = pendingVictim, w = pendingWeapon;
            pendingKiller = pendingVictim = pendingWeapon = "";
            AddKill(k, v, w);
        }
        RefreshStatus();
        if (!playInfo) SetVisiblePlayInfo(false);
    }

    /// <summary>KillLog_OnGameStart (mode 0x13): the killer cleared and the game on; the play info shown and the counts refreshed.
    /// The caller opens the HUD.</summary>
    public void OnGameStart()
    {
        KillerId = 0;
        KillerName = "";
        InGame = true;
        SetVisiblePlayInfo(true);
        RefreshStatus();
    }

    /// <summary>CloseGameHud: the game is over for this HUD.</summary>
    public void EndGame() => InGame = false;

    /// <summary>
    /// AddKill (GMS 0x89be30, survivalkilllogdialog.cpp:175-226): the local player as the victim keeps the killer's name and
    /// character id; before the movie is up the pair waits; without a local player nothing more. Else "addKill" with
    /// {attackerName, targetName, myName, isMyLog}; the own kill plays BattleField_Kill and logs 0x973 with the victim, the own
    /// death logs 0x972 with the killer (chat kind 0x14); either one plays System_KillPlayer.
    /// isMyLog: the movie colours a line by it (SurvivalKillLogDialog.updateMemberInfo, its debug lines pass it); it is the own kill
    /// or death the restore's myName stands for.
    /// </summary>
    public void AddKill(string killer, string victim, string weapon = "")
    {
        killer ??= "";
        victim ??= "";
        weapon ??= "";
        string me = MyName();
        if (me != null && victim.Length != 0 && victim == me)
        {
            KillerName = killer;
            KillerId = killer.Length != 0 ? CharacterIdByName(killer) : 0;
        }
        if (Host?.Entity == null)
        {
            pendingKiller = killer;
            pendingVictim = victim;
            pendingWeapon = weapon;
            return;
        }
        if (me == null) return;
        bool ownKill = killer.Length != 0 && killer == me, ownDeath = victim.Length != 0 && victim == me;
        if (Gms2())
        {
            string target = Model.ShownName(victim);
            Host.Invoke(Host.Entity, "addKill", Host.Obj(("attackerName", Model.ShownName(killer)),
                ("targetName", weapon.Length != 0 ? target + " (" + weapon + ")" : target), ("isMyLog", (object)(ownKill || ownDeath))));
            if (ownKill)
            {
                Sound(KillSound);
                ChatLine(ClientFormat.Format(Common(KillText), target), Gms2ChatKind);
            }
            if (ownDeath) ChatLine(ClientFormat.Format(Common(DieText), Model.ShownName(killer)), Gms2ChatKind);
            if (ownKill || ownDeath) Sound(KillPlayerSound);
            return;
        }
        Host.Invoke(Host.Entity, "addKill", Host.Obj(("attackerName", Model.ShownName(killer)), ("targetName", Model.ShownName(victim)), ("myName", Model.ShownName(me)), ("isMyLog", (object)(ownKill || ownDeath))));
        if (ownKill)
        {
            Sound(KillSound);
            if (victim.Length != 0) ChatLine(ClientFormat.Format(Common(KillText), Model.ShownName(victim)), ChatKind);
        }
        if (ownDeath && killer.Length != 0) ChatLine(ClientFormat.Format(Common(DieText), Model.ShownName(killer)), ChatKind);
        if (ownKill || ownDeath) Sound(KillPlayerSound);
    }

    /// <summary>Mode 0x19 on the global client: type 1 names the npc as the killer; else the weapon is a skill (kind 1) or an additional
    /// effect, and a player who killed himself is shown as killed by it. The Korean window shows the two names alone.</summary>
    public void AddKill(SurvivalKill kill)
    {
        if (!Gms2()) { AddKill(kill.Killer, kill.Victim); return; }
        string killer = kill.Killer ?? "", weapon = "";
        if (kill.Type == 1) killer = NpcName(kill.Value) ?? "";
        else
        {
            weapon = (kill.Weapon == 1 ? SkillName(kill.Value) : EffectName(kill.Value)) ?? "";
            if (killer == kill.Victim) (killer, weapon) = (weapon, "");
        }
        AddKill(killer, kill.Victim, weapon);
    }

    /// <summary>Global vfunc_72: once a second the count of the players watching the local one, sent to the movie when it changed.</summary>
    public void Tick()
    {
        if (Host?.Entity == null || !Gms2()) return;
        long now = NowMs();
        if (now < countAt) return;
        countAt = now + ObserverCountMs;
        int n = ObserverCount();
        if (n == observers) return;
        observers = n;
        if (Host.Has(Host.Entity, "setObserverCount")) Host.Invoke(Host.Entity, "setObserverCount", n);
    }

    /// <summary>RefreshStatus (GMS 0x89c2a0): setStatus(alive, participants, own kills), i.e. the restore's m_killA, m_killB, m_alive.
    /// The movie shows the first as the survivors and the third (below 65535) as the own kills.</summary>
    public void RefreshStatus()
    {
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "setStatus", Survival.Alive, Survival.Participants, Survival.OwnKills);
    }

    /// <summary>SetVisiblePlayInfo (GMS 0x89c500): kept, then "setVisiblePlayInfo".</summary>
    public void SetVisiblePlayInfo(bool visible)
    {
        playInfo = visible;
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "setVisiblePlayInfo", visible);
    }
}
