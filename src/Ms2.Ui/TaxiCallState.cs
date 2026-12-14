using System;
using Ms2.Net.Packets;
using Ms2.Net.Wire;

namespace Ms2.Ui;

/// <summary>
/// StateTaxiCall (actor state 0x25, client/ms2/statetaxicalldata.cpp) for the local player: the phases of a taxi ride. The state
/// starts in phase 0x65 for the call duration (TaxiCallDuration, or TaxiCallBestDriverDuration from the best driver level), and
/// vfunc_3 (@0x1417fd690, :266-310) moves it on whenever the elapsed time reaches the end: 0x65 -> 0x66 (+1.9 s), 0x66 -> 0x67
/// (+0.45 s), 0x67 -> 0x68 (+0.45 s), 0x68 -> 0x69 (+1.0 s), 0x69 -> 0x6a (+3.0 s) and, in 0x69, RequestTaxi mode 1 goes out
/// once (the own player only); at the end of 0x6a the state returns to idle (state 1). The server moves the player.
/// The taxi effects (SpawnTaxiEffect @0x1417fdc00, <see cref="TaxiEffectPlacement"/>) go out at the ends of 0x65 (m_strCall),
/// 0x66 (m_strArrive) and 0x68 (m_strLeave): <see cref="EffectKeys"/> names them in CommonResource, <see cref="SpawnEffect"/> plays them.
/// The animation Object_React_B plays at the start, the idle and (m_bSurprise = 0.9 &lt; FUN_140768090(), <see cref="Surprise"/>) the
/// face suprise_A at the end of 0x65.
/// The voice PC_Taxi_Call plays after the bar opens.
/// The owner's body hides at the end of 0x67 (vfunc_23(1), :268) and shows again when the state is left (vfunc_5's vfunc_23(0),
/// @0x1417fd600, <see cref="SetShown"/>).
/// STILL-OPEN: the camera / cube
/// calls (SendRequestCube) are not ported; the phase times, the effects, the send, the body and the idle return are.
/// </summary>
public sealed class TaxiCallState
{
    /// <summary>The actor state id (TaxiStationAction.StateTaxiCall).</summary>
    public const int StateId = TaxiStationAction.StateTaxiCall;
    public const int Call = 0x65, Arrive = 0x66, Board = 0x67, Ride = 0x68, Leave = 0x69, Away = 0x6a;

    /// <summary>The packet sink (FUN_140710590).</summary>
    public Action<IOutPacket> Send;

    /// <summary>m_n10: the phase, 0 before <see cref="Begin"/>.</summary>
    public int Phase { get; private set; }
    /// <summary>The state returned to idle (vfunc_3's default case, or vfunc_4 without data).</summary>
    public bool Finished { get; private set; }
    /// <summary>StateTaxiCallData::m_nTaxiId, the station field to ride to.</summary>
    public int TaxiId { get; private set; }
    /// <summary><see cref="TaxiId"/> as text (StateTaxiCallData::vfunc_1, statetaxicalldata.cpp:136-140, the own record's data), made once
    /// in <see cref="Begin"/>; the own idle record reads it every frame.</summary>
    public string TaxiIdText { get; private set; } = "";
    /// <summary>FUN_1417b8560: the owner is the local player (the send and the casting bar apply to it only).</summary>
    public bool Local { get; private set; }

    /// <summary>m_strCall, m_strArrive, m_strLeave: the effect xml played at the ends of 0x65, 0x66 and 0x68 (empty: none).</summary>
    public string CallEffect = "", ArriveEffect = "", LeaveEffect = "";
    /// <summary>m_bSurprise (0.9 &lt; FUN_140768090(), vfunc_4 :201): the effects' turn drops its quarter turn.</summary>
    public bool Surprise;
    /// <summary>SpawnTaxiEffect (@0x1417fdc00): the effect xml to insert; the host places it by <see cref="TaxiEffectPlacement"/>.</summary>
    public Action<string> SpawnEffect;
    /// <summary>The call's casting bar (vfunc_4 :228-231, GetCastingBar(0x4e72)->StartCastingText(0, GetStringCommon(0x64b), nDuration,
    /// false, true, L"")): the text and the duration in ms; the local player only. Unset: no bar.</summary>
    public Action<string, int> StartCasting;
    /// <summary>The bar closed (vfunc_5 @0x1417fd600, FUN_1418e1390), the local player only, when the state is left.</summary>
    public Action CancelCasting;
    /// <summary>PlayAnimation("Object_React_B", 1.0f, false, false) (vfunc_4 :227): the owner's call animation, resolved and played
    /// with its kf's own cycle (<see cref="SequenceResolve"/>); object_react_b loops (cycle 0) until <see cref="PlayIdle"/>.</summary>
    public Action<string> PlayAnimation;
    /// <summary>PlayAnimationById(0) (vfunc_3, end of 0x65): the owner's idle.</summary>
    public Action PlayIdle;
    /// <summary>FUN_14166ef10("suprise_A", 1, 0, false) (vfunc_3, end of 0x65 when <see cref="Surprise"/>): the owner's face.</summary>
    public Action<string> PlayFace;
    /// <summary>vfunc_59(1) (vfunc_3's default case :295, vfunc_6 :324, vfunc_4 without data :174): the owner goes to StateIdle,
    /// whose vfunc_4 ends with the rest face, FUN_14166f8f0(0, 1) (stateidle.cpp:190), which clears the face's effects. Run
    /// after the call's own end (<see cref="LeaveState"/>), as ChangeState runs the old state's vfunc_5 first.</summary>
    public Action EnterIdle;
    /// <summary>FUN_1417b8370()->vfunc_23(hidden) on the owner pc's body: false at the end of 0x67 (vfunc_3 :268), true when the state is
    /// left (vfunc_5 @0x1417fd600, which vfunc_6's and the default case's vfunc_59(1) run as well). True: shown.</summary>
    public Action<bool> SetShown;
    /// <summary>PlaySystemSound(s_strTaxiCall, "") (vfunc_4 :232): the system sound row, local player only, after the bar opens.</summary>
    public Action<string> PlaySound;
    /// <summary>vfunc_4 with its data for the own pc (statetaxicalldata.cpp:179-184): a held item goes with PC::SendRequestCube
    /// (<see cref="HeldItemState.TaxiCall"/>), before the call animation.</summary>
    public Action ReleaseHeldItem;
    /// <summary>s_strTaxiCall (statetaxicalldata.cpp:30), a system sound row of table/systemsound.xml (the pc's voice by gender and job).</summary>
    public const string CallSound = "PC_Taxi_Call";
    /// <summary>The call animation's sequence name (vfunc_4 :227).</summary>
    public const string CallAnimation = "Object_React_B";
    /// <summary>The surprised face's name (vfunc_3).</summary>
    public const string SurpriseFace = "suprise_A";

    /// <summary>The CommonResource keys of m_strCall, m_strArrive and m_strLeave (vfunc_4 :188-199): EFFECT_TAXI_ARRIVE (+0x368),
    /// _WAIT (+0x370), _LEAVE (+0x378), the _BESTDRIVER ones (+0x388-0x398) from TaxiCallBestDriverLevel (FUN_141b71c00).</summary>
    public static (string Call, string Arrive, string Leave) EffectKeys(bool bestDriver) => bestDriver
        ? ("EFFECT_TAXI_ARRIVE_BESTDRIVER", "EFFECT_TAXI_WAIT_BESTDRIVER", "EFFECT_TAXI_LEAVE_BESTDRIVER")
        : ("EFFECT_TAXI_ARRIVE", "EFFECT_TAXI_WAIT", "EFFECT_TAXI_LEAVE");

    long elapsed, end;      // m_nElapsed, m_nEnd (ms)

    /// <summary>FUN_14028d260 (commonutil.cpp:610): seconds to milliseconds, (long)(f * 1000.0f).</summary>
    static long Ms(float seconds) => (long)(seconds * 1000.0f);

    /// <summary>vfunc_4 (@0x1417fd1d0, :201-236): phase 0x65 ending after <paramref name="durationMs"/>. <paramref name="hasData"/>
    /// false (the data is not a StateTaxiCallData): the state returns to idle.</summary>
    public void Begin(bool hasData, int taxiId, int durationMs, bool local)
    {
        if (!hasData) { Finished = true; EnterIdle?.Invoke(); return; }
        Phase = Call;
        if (taxiId != TaxiId || TaxiIdText.Length == 0) TaxiIdText = taxiId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        TaxiId = taxiId;
        Local = local;
        elapsed = 0;
        end = durationMs;
        Finished = false;
        if (local) ReleaseHeldItem?.Invoke();                    // :179-184
        PlayAnimation?.Invoke(CallAnimation);                    // :227, before the local-only bar
        if (local)
        {
            StartCasting?.Invoke(CastText, durationMs);          // :228-231
            PlaySound?.Invoke(CallSound);                        // :232
        }
    }

    /// <summary>Common string 0x64b, the bar's text; the host sets it (<c>MessageBoxData.Common(0x64b)</c>).</summary>
    public string CastText = "";

    /// <summary>The duration by the player's level (:218-226): TaxiCallBestDriverDuration from TaxiCallBestDriverLevel (FUN_141b71c00),
    /// else TaxiCallDuration.</summary>
    public static int Duration(int level, int bestDriverLevel, int callMs, int bestDriverMs) => level >= bestDriverLevel ? bestDriverMs : callMs;

    /// <summary>CStateManager::ChangeState (statemanager.cpp:291) leaving StateTaxiCall: the old state's vfunc_5 (statetaxicalldata.cpp
    /// ~:222) only closes the casting bar and the camera, and the state is swapped in every phase, 0x69 included, so the call ends and
    /// RequestTaxi mode 1 never goes out. Run when the owner's state is set (the server's UserState, OnDeadUser's vfunc_137, a move
    /// input in 0x65, a ride, a skill's cast).</summary>
    public void LeaveState()
    {
        if (Finished) return;
        if (Local) CancelCasting?.Invoke();   // vfunc_5 @0x1417fd600: the local player's bar closes
        SetShown?.Invoke(true);               // and the pc shows, vfunc_23(0)
        Finished = true;
    }

    /// <summary>vfunc_6 (@0x1417fdae0, :318-324), the hit reaction hook (pc.cpp:952/1075, "hit while dead" in statedead.h): back to
    /// idle (state 1) unless the phase is 0x69. It is not "leave the state", see <see cref="LeaveState"/>. Its caller is the own
    /// player's damage hit that keeps the state (<see cref="OwnCallHits.Kept"/>). A left state takes no hit. vfunc_6's vfunc_23(0)
    /// is the shown body of <see cref="LeaveState"/>, which its vfunc_59(1) runs first.</summary>
    public void Cancel()
    {
        if (Finished || Phase == Leave) return;
        LeaveState();
        EnterIdle?.Invoke();
    }

    /// <summary>StateTaxiCall::vfunc_8 (statetaxicalldata.cpp:302-304) returns before State::vfunc_8 (state.cpp:~632, the queued
    /// skill's cast) while m_n10 is not 0x65: in phases 0x66-0x6a no skill fires. In 0x65 one does, and the cast's state change ends
    /// the call (<see cref="LeaveState"/>).</summary>
    public bool HoldsSkill => !Finished && Phase != 0 && Phase != Call;

    /// <summary>MyPC::vfunc_102 (mypc.cpp:1205-1222): the call ends only when the cast enters the skill state (vfunc_59(0x10)), i.e. the
    /// level has a sequence name. A skill without one (the ridee path, FireFirstAttack) and the bind-confirm box path keep StateTaxiCall,
    /// which goes on to 0x66.</summary>
    public void SkillCast(bool entersSkillState) { if (entersSkillState) LeaveState(); }

    /// <summary>vfunc_8 (@0x1417d9e0, :302-315) with the move direction: in phase 0x65 a move input sends the owner to the walk state
    /// (state 2), which leaves this one through <see cref="LeaveState"/>, and the input goes on to the walk; in the other phases the
    /// state holds the body. True: the move input is held this frame.</summary>
    public bool HoldsMove(bool moveInput)
    {
        if (Finished || Phase == 0) return false;
        if (moveInput && Phase == Call) { LeaveState(); return false; }
        return true;
    }

    /// <summary>vfunc_3: <paramref name="seconds"/> of game time.</summary>
    public void Tick(double seconds)
    {
        if (Finished || Phase == 0) return;
        elapsed += Ms((float)seconds);
        if (elapsed < end) return;
        switch (Phase)
        {
            case Call:
                Next(Arrive, 1.9f);
                Spawn(CallEffect);
                PlayIdle?.Invoke();
                if (Surprise) PlayFace?.Invoke(SurpriseFace);
                break;
            case Arrive: Next(Board, 0.45f); Spawn(ArriveEffect); break;
            case Board: Next(Ride, 0.45f); SetShown?.Invoke(false); break;
            case Ride: Next(Leave, 1.0f); Spawn(LeaveEffect); break;
            case Leave:
                Next(Away, 3.0f);
                if (Local) Send?.Invoke(new RequestTaxiRide(TaxiId));
                break;
            default: LeaveState(); EnterIdle?.Invoke(); break;
        }
    }

    void Spawn(string effect)
    {
        if (!string.IsNullOrEmpty(effect)) SpawnEffect?.Invoke(effect);
    }

    void Next(int phase, float addSeconds)
    {
        Phase = phase;       // FUN_1417fdbc0 (:337-341)
        end += Ms(addSeconds);
    }
}
