using Ms2.Quest;
using Ms2.Net.Packets;

namespace Ms2.Ui.Hud;

/// <summary>A fighter as the observer dialog reads it from the field's PC (WorldService::FUN_141bd1530 by character id): its
/// name (vfunc_77), its job code (GetSubJob), its profile picture path (FUN_141028be0(id, PC::FUN_1416612e0, 1, "")) and
/// whether it is the local player's enemy (MyPC::vfunc_122, pc.cpp:3112).</summary>
public readonly record struct ObserverFighter(string Name, int SubJob, string ProfileUrl, bool Enemy);

/// <summary>
/// UIPvPObserverDialog (client/ms2/uipvpobserverdialog.cpp, UI id 0x4e96, type name "PvPObserverDialog", movie
/// uipvpobserverdialog): the two fighters of an arena or rank duel match with their names, status, job marks, portraits and hp
/// bars, the match time and the camera buttons. Trigger type 0xf kinds 2 and 5 (CTriggerService::FUN_141862110,
/// triggerservice.cpp:527-629) set its match (<see cref="SetNormalMatchInfo"/> / <see cref="SetDuelMatchInfo"/>) and open it,
/// or start its close when either id is 0 (<see cref="StartClosingUI"/>). The ctor (@0x141a911b0) sets SetTweenEnabled(0) and
/// SetFlag(0, 1), duel off and the center team 0. The controller is kept between opens like the client's dialog object; each
/// open loads a new movie with no win marks, so the shown win marks (m_nShownWins) start from none again at each load.
/// </summary>
public sealed class PvPObserverDialogController : UiController
{
    /// <summary>The UI id (vfunc_48).</summary>
    public const int UiId = 0x4e96;
    public const string Name = "PvPObserverDialog";
    /// <summary>The common resource key of the countdown effect (CommonResource +0x2f0, the trigger timer's too).</summary>
    public const string TimeLimitEffectKey = "timeLimit";

    public override string Movie => "uipvpobserverdialog";        // GetSwfFileName: "UI" + GetTypeName
    /// <summary>PvPObserverDialog's own method (scaleform.ms2.controls.dialog.PvPObserverDialog).</summary>
    protected override string EntityMethod => "setWinMark";
    public override string TypeName => Name;                       // GetTypeName (@0x141a912a0)
    protected override bool TweenEnabled => false;                 // ctor SetTweenEnabled(0)
    public override bool AlwaysOn => true;                         // ctor SetFlag(0, 1)

    /// <summary>Unk_PvPObsSide (uipvpobserverdialog.h:18): one fighter's kept values.</summary>
    public sealed class Side
    {
        public long CharacterId, Hp, MaxHp;
        /// <summary>m_nShownWins: the wins the movie's win mark shows.</summary>
        public int ShownWins;
        public int Wins, Rating;
    }

    /// <summary>m_178 (left) and m_1a0 (right).</summary>
    public readonly Side Left = new(), Right = new();
    /// <summary>m_1d4: the match is a rank duel (kind 5).</summary>
    public bool Duel { get; private set; }
    /// <summary>m_1c8: the center camera's team (kind 5's last i32), 0 for a normal match.</summary>
    public int CenterTeam { get; private set; }
    /// <summary>m_1d5: the local player watches (neither fighter is the local player).</summary>
    public bool Spectating { get; private set; }

    /// <summary>The local PC's character id (GetLocalPlayer, then FUN_141656a80), null without a local PC.</summary>
    public Func<long?> OwnCharacterId = () => null;
    /// <summary>The field's PC of the character id, null when none is here.</summary>
    public Func<long, ObserverFighter?> FindFighter = _ => null;
    /// <summary>MyPC::StartObserving on the field's PC of the character id (onObserveLeft / onObserveRight).</summary>
    public Action<long> StartObserving;
    /// <summary>MyPC::FUN_14152a640(team) (mypc.cpp:3861): the team camera (onObserveCenter).</summary>
    public Action<int> ObserveCenter;
    /// <summary>MyPC::StopObserving at the close.</summary>
    public Action StopObserving;
    /// <summary>UIDamageText (0x4e32) SetObserver.</summary>
    public Action<bool> DamageTextObserver;
    /// <summary>UIDamageText (0x4e32) SetObservedId.</summary>
    public Action<long> DamageTextObservedId;
    /// <summary>The field timer it reads (WorldService FUN_141bc6fb0).</summary>
    public WorldTimer Timer = new();
    /// <summary>CMainSystem::GetServerTick; 0 makes the timer read as unset.</summary>
    public Func<int> ServerTick = () => 0;
    /// <summary>CEffectService FUN_1411a49c0 (a kind 0 effect of the name): its handle, 0 when none started.</summary>
    public Func<string, int> PlayEffect;
    /// <summary>CEffectService FUN_1411a6060: the effect of the handle removed.</summary>
    public Action<int> StopEffect;

    int effect;           // m_1d0
    bool effectPlayed;    // m_1cc
    int shownMin = -1, shownSec = -1;   // the minutes and seconds setTime was given last on this movie

    /// <summary>The texts the last refresh gave the movie, for checks: (setName, setStatus, setJob, setProfile) as left/right.</summary>
    public (string L, string R) ShownNames { get; private set; }
    public (string L, string R) ShownStatus { get; private set; }
    public (string L, string R) ShownJobs { get; private set; }
    public (string L, string R) ShownProfiles { get; private set; }
    /// <summary>setCameraEnable / setCenterCameraEnable as last given.</summary>
    public (bool Camera, bool Center) ShownCameraButtons { get; private set; }
    /// <summary>The text setTime was given last.</summary>
    public string ShownTime { get; private set; } = "";
    public bool EffectRunning => effect != 0;

    /// <summary>vfunc_65 (@0x141a912f0), at the open: the countdown effect may play again. The new movie shows no win marks and no
    /// time yet, so the refresh after the load redraws the marks of the kept wins and the next frame sets the time.</summary>
    public override void OnLoadCompleteBeforeBase()
    {
        effectPlayed = false;
        Left.ShownWins = Right.ShownWins = 0;
        shownMin = shownSec = -1;
    }

    /// <summary>OnLoadComplete (@0x141a91640): UIDialog's, then the refresh.</summary>
    public override void OnLoadComplete()
    {
        base.OnLoadComplete();
        Refresh();
    }

    /// <summary>SetNormalMatchInfo (@0x141a91940): both sides' id, hp, max hp and wins; no center team, no duel; the refresh.</summary>
    public void SetNormalMatchInfo(TriggerPvpMatch m)
    {
        Copy(Left, m.First, false);
        Copy(Right, m.Second, false);
        CenterTeam = 0;
        Duel = false;
        Refresh();
    }

    /// <summary>SetDuelMatchInfo (@0x141a91a30): the same with the ratings and the center team; duel on; the refresh.</summary>
    public void SetDuelMatchInfo(TriggerPvpMatch m)
    {
        Copy(Left, m.First, true);
        Copy(Right, m.Second, true);
        CenterTeam = m.CenterTeam;
        Duel = true;
        Refresh();
    }

    /// <summary>CTriggerService::FUN_141862110 kinds 2 and 5 (triggerservice.cpp:556-597) after the field timer is set: either id 0
    /// starts the close; else the match info (normal for kind 2, duel for kind 5), and true: the caller opens the dialog
    /// (OpenDialog(0x4e96)).</summary>
    public bool OnTrigger(TriggerDialogCommand c)
    {
        if (c.Match is not { } m || c.Kind is not (TriggerDialogCommand.PvpObserver or TriggerDialogCommand.PvpDuel)) return false;
        if (m.First.CharacterId == 0 || m.Second.CharacterId == 0)
        {
            StartClosingUI();
            return false;
        }
        if (c.Kind == TriggerDialogCommand.PvpDuel) SetDuelMatchInfo(m);
        else SetNormalMatchInfo(m);
        return true;
    }

    static void Copy(Side s, TriggerPvpSide p, bool rating)
    {
        s.CharacterId = p.CharacterId;
        s.Hp = p.Hp;
        s.MaxHp = p.MaxHp;
        s.Wins = p.Wins;
        if (rating) s.Rating = p.Rating;
    }

    /// <summary>Streamer mode switched: both fighters again.</summary>
    public override void OnStreamerModeChanged()
    {
        if (!IsClosed && Host?.Entity != null) Refresh();
    }

    /// <summary>
    /// FUN_141a91b40 (@0x141a91b40): with a local PC and the movie loaded, each side's PC found in the field gives its name, its
    /// status (a duel: s_rank_duel_ui_rating of the rating; else common 0x89a of the wins, or 0x89b with none), "_job" and its
    /// portrait; both hp bars; the camera buttons only while the local player is neither fighter; the duel marks; a win mark
    /// for a side whose wins changed; and while spectating the damage text's observer mode, which follows the right fighter
    /// when neither side is the local player's enemy.
    /// </summary>
    public void Refresh()
    {
        if (OwnCharacterId() is not long me) return;
        if (Host?.Entity == null) return;
        var e = Host.Entity;
        var (nameL, statusL, jobL, profileL, enemyL, _) = Read(Left);
        var (nameR, statusR, jobR, profileR, enemyR, foundR) = Read(Right);
        ShownNames = (nameL, nameR);
        ShownStatus = (statusL, statusR);
        ShownJobs = (jobL, jobR);
        ShownProfiles = (profileL, profileR);
        Host.Invoke(e, "setName", nameL, nameR);
        Host.Invoke(e, "setStatus", statusL, statusR);
        Host.Invoke(e, "setJob", jobL, jobR);
        Host.Invoke(e, "setProfile", profileL, profileR);
        SetFighterHp(Left.CharacterId, Left.Hp, Left.MaxHp);
        SetFighterHp(Right.CharacterId, Right.Hp, Right.MaxHp);
        Spectating = !(Left.CharacterId == me || Right.CharacterId == me);
        bool center = Spectating && CenterTeam != 0;
        ShownCameraButtons = (Spectating, center);
        Host.Invoke(e, "setCameraEnable", Spectating);
        Host.Invoke(e, "setDuelMode", Duel);
        // the GMS2 movie has no center button and no setCenterCameraEnable (its client does not call it)
        if (Host.Has(e, "setCenterCameraEnable")) Host.Invoke(e, "setCenterCameraEnable", center);
        if (Left.ShownWins != Left.Wins)
        {
            Host.Invoke(e, "setWinMark", true, Left.Wins);
            Left.ShownWins = Left.Wins;
        }
        if (Right.ShownWins != Right.Wins)
        {
            Host.Invoke(e, "setWinMark", false, Right.Wins);
            Right.ShownWins = Right.Wins;
        }
        if (Spectating)
        {
            DamageTextObserver?.Invoke(true);
            if (!enemyL && !enemyR) DamageTextObservedId?.Invoke(foundR ? Right.CharacterId : 0);
        }
    }

    (string Name, string Status, string Job, string Profile, bool Enemy, bool Found) Read(Side s)
    {
        if (FindFighter(s.CharacterId) is not { } pc) return ("", "", "", "", false, false);
        var t = Model.Tables;
        string status = Duel ? ClientFormat.Format(t.Common("s_rank_duel_ui_rating") ?? "", s.Rating)
            : s.Wins > 0 ? ClientFormat.Format(t.Common(0x89a), s.Wins) : t.Common(0x89b);
        return (ShownName(pc.Name), status, "_" + pc.SubJob, pc.ProfileUrl ?? "", pc.Enemy, true);
    }

    /// <summary>SetFighterHp (@0x141a92b10): the side of the character id keeps the hp and gets setHpBarLeft / setHpBarRight; an id
    /// of neither side does nothing. PC::vfunc_74 (pc.cpp:1503) calls it on each hp change of a PC with a PvP point.</summary>
    public void SetFighterHp(long characterId, long hp, long maxHp)
    {
        if (Host?.Entity == null) return;
        if (characterId == Left.CharacterId)
        {
            Left.Hp = hp;
            Left.MaxHp = maxHp;
            Host.Invoke(Host.Entity, "setHpBarLeft", (double)hp, (double)maxHp);
        }
        else if (characterId == Right.CharacterId)
        {
            Right.Hp = hp;
            Right.MaxHp = maxHp;
            Host.Invoke(Host.Entity, "setHpBarRight", (double)hp, (double)maxHp);
        }
    }

    /// <summary>StartClosingUI (@0x141a92c80): the movie's close frames, whose last calls onClose.</summary>
    public void StartClosingUI()
    {
        if (Host?.Entity == null) return;
        Host.Invoke(Host.Entity, "startClosingUI");
    }

    /// <summary>
    /// vfunc_72 (@0x141a91400), each frame while open: the timer run out with its flag closes; otherwise setTime of the minutes
    /// and seconds ("%02d%02d"); at 0:00 the countdown effect stops, and once per open, at ten seconds or less, it starts.
    /// </summary>
    public void Update()
    {
        if (Host?.Entity == null || IsClosed) return;
        Timer.Get(ServerTick(), out int min, out int sec, out _, out int flag);
        if (flag != 0 && min == 0 && sec == 0)
        {
            Close();
            return;
        }
        if (min != shownMin || sec != shownSec)
        {
            // The client sets the same "%02d%02d" text each frame; the movie's text changes only with it, so it is set on a change
            // (no string and argument array per frame).
            shownMin = min;
            shownSec = sec;
            ShownTime = $"{min:00}{sec:00}";
            Host.Invoke(Host.Entity, "setTime", ShownTime);
        }
        if (min == 0 && sec == 0) RemoveEffect();
        else if (!effectPlayed && min == 0 && sec <= 10)
        {
            effect = PlayEffect?.Invoke(Model.Tables.CommonResource(TimeLimitEffectKey)) ?? 0;
            effectPlayed = true;
        }
    }

    void RemoveEffect()
    {
        if (effect == 0) return;
        StopEffect?.Invoke(effect);
        effect = 0;
    }

    /// <summary>vfunc_67 (@0x141a91330): the effect removed; while spectating the damage text leaves its observer mode; UIDialog's
    /// close; then MyPC::StopObserving.</summary>
    public override void Close()
    {
        RemoveEffect();
        if (Spectating)
        {
            DamageTextObserver?.Invoke(false);
            DamageTextObservedId?.Invoke(0);
        }
        base.Close();
        if (OwnCharacterId() != null) StopObserving?.Invoke();
    }

    /// <summary>vfunc_28 (@0x141a916d0), with a local PC only: OnClose closes; onObserveLeft / onObserveRight watch that side's
    /// PC when it is in the field; onObserveCenter runs the team camera of <see cref="CenterTeam"/>.</summary>
    public override bool OnCallback(string name, object[] args)
    {
        if (OwnCharacterId() == null) return false;
        if (name.Equals("OnClose", StringComparison.OrdinalIgnoreCase)) { Close(); return true; }
        if (name.Equals("onObserveLeft", StringComparison.OrdinalIgnoreCase)) Observe(Left.CharacterId);
        else if (name.Equals("onObserveRight", StringComparison.OrdinalIgnoreCase)) Observe(Right.CharacterId);
        else if (name.Equals("onObserveCenter", StringComparison.OrdinalIgnoreCase)) ObserveCenter?.Invoke(CenterTeam);
        else return false;
        return true;
    }

    void Observe(long characterId)
    {
        if (FindFighter(characterId) != null) StartObserving?.Invoke(characterId);
    }
}
