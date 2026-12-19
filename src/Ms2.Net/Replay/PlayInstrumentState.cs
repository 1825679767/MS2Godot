using System.Numerics;

namespace Ms2.Net.Replay;

/// <summary>The six animation sequence names of a CInstrumentData row (unit_14072bdc0_instrumenttable.cpp:60-65).</summary>
public readonly record struct InstrumentAnimations(
    string Ready,
    string PlayIdle,
    string PlayLevel1,
    string PlayLevel2,
    string PlayLevel3,
    string PlayLevel4);

/// <summary>
/// StatePlayInstrument (state 0x2f, client/ms2/stateplayinstrumentdata.cpp:210-690; state.cpp:892): the actor state of
/// an own or remote PC playing an instrument. Manages sub-states (0x7d idle/ready, 0x7e direct notes, 0x7f solo score,
/// 0x80 ensemble ready, 0x81 remote score), level animations gated by instrument mastery grade (PC::GetMasteryGrade(2)),
/// MML tempo animation speed (CInstrumentManager::PlayEvents @0x140d0ac80, instrumentmanager.cpp:1388), and the own PC's
/// fall / 50-unit drift exits (vfunc_3 @0x140ddf4b0, stateplayinstrumentdata.cpp:425-432).
/// </summary>
public sealed class PlayInstrumentState
{
    public const int StateId = 0x2f;
    public const int SubIdle = 0x7d;
    public const int SubNotes = 0x7e;
    public const int SubScore = 0x7f;
    public const int SubEnsemble = 0x80;
    public const int SubRemote = 0x81;
    /// <summary>Distance in MS2 units from entry position that exits the state to StateIdle (stateplayinstrumentdata.cpp:429).</summary>
    public const float MaxDriftDistance = 50.0f;

    public enum OwnExit : byte { None, Fall, Idle }

    public bool Active { get; private set; }
    /// <summary>The instrument item id synced in StateSyncObject +0x64 (StatePlayInstrumentData::vfunc_1/vfunc_2, :186-197).</summary>
    public int ItemId { get; private set; }
    /// <summary>The instrument table id (item param1, StatePlayInstrumentData::GetInstrumentId @0x140dde200).</summary>
    public int InstrumentId { get; private set; }
    /// <summary>The instrument id as a GMS2 record writes it ("%d", GMS2 StatePlayInstrumentData::vfunc_1 @0x1407555f0), made once
    /// on <see cref="Enter"/>; null when there is no instrument id, so no string goes out.</summary>
    public string InstrumentIdText { get; private set; }
    /// <summary>Current sub-state m_n10 (0x7d..0x81).</summary>
    public int Sub { get; private set; }
    /// <summary>m_bA0: true once a score M-event requested a level animation (keeps replaying <see cref="LastAnim"/> on sequence end).</summary>
    public bool HasEventMotion { get; private set; }
    /// <summary>m_strLastAnim: last sequence played on the owner.</summary>
    public string LastAnim { get; private set; } = "";
    /// <summary>m_vPos: owner's MS2 position on state entry (stateplayinstrumentdata.cpp:321).</summary>
    public Vector3 EnterPos { get; private set; }
    /// <summary>PC::m_fAnimSpeed (FUN_14165ebb0 / FUN_14165eb80): tempo / 120.0f while playing a score, 1.0f otherwise.</summary>
    public float AnimSpeed { get; private set; } = 1.0f;
    public InstrumentAnimations Anims { get; private set; }

    /// <summary>The CommonResource keys START_MUSIC (+0x588) and STOP_MUSIC (+0x590): the one-shots of the state's enter and exit
    /// (stateplayinstrumentdata.cpp:227-330 and the exit; commonresource.cpp:248-249).</summary>
    public const string StartMusicKey = "EFFECT_INSTRUMENT_START_MUSIC", StopMusicKey = "EFFECT_INSTRUMENT_STOP_MUSIC";

    /// <summary>
    /// The commonResource.xml key of the state effect StatePlayInstrument::FUN_140ddfc00 (@0x140ddfc00,
    /// stateplayinstrumentdata.cpp:481-587) starts on each sub change: 0x7e PLAY_DIRECT (+0x518, expensive +0x550), 0x7f PLAY_SCORE_SOLO
    /// (+0x520 / +0x558), 0x80 WAIT_SCORE_ENSEMBLE (+0x528 / +0x560), 0x81 PLAY_SCORE_ENSEMBLE (+0x530 / +0x568); the player being a
    /// buddy swaps 0x7e, 0x7f and 0x81 to the MUTE_ variants (+0x538 / +0x570, +0x540 / +0x578, +0x548 / +0x580). Sub 0x7d has none;
    /// null.
    /// </summary>
    public static string StateEffectKey(int sub, bool expensive, bool buddy)
    {
        // constants: the key is looked up at each sub change, which allocates nothing
        return sub switch
        {
            SubNotes => buddy ? (expensive ? "EFFECT_INSTRUMENT_MUTE_DIRECT_EXPENSIVE" : "EFFECT_INSTRUMENT_MUTE_DIRECT") : (expensive ? "EFFECT_INSTRUMENT_PLAY_DIRECT_EXPENSIVE" : "EFFECT_INSTRUMENT_PLAY_DIRECT"),
            SubScore => buddy ? (expensive ? "EFFECT_INSTRUMENT_MUTE_SCORE_SOLO_EXPENSIVE" : "EFFECT_INSTRUMENT_MUTE_SCORE_SOLO") : (expensive ? "EFFECT_INSTRUMENT_PLAY_SCORE_SOLO_EXPENSIVE" : "EFFECT_INSTRUMENT_PLAY_SCORE_SOLO"),
            SubEnsemble => expensive ? "EFFECT_INSTRUMENT_WAIT_SCORE_ENSEMBLE_EXPENSIVE" : "EFFECT_INSTRUMENT_WAIT_SCORE_ENSEMBLE",
            SubRemote => buddy ? (expensive ? "EFFECT_INSTRUMENT_MUTE_SCORE_ENSEMBLE_EXPENSIVE" : "EFFECT_INSTRUMENT_MUTE_SCORE_ENSEMBLE") : (expensive ? "EFFECT_INSTRUMENT_PLAY_SCORE_ENSEMBLE_EXPENSIVE" : "EFFECT_INSTRUMENT_PLAY_SCORE_ENSEMBLE"),
            _ => null,
        };
    }

    /// <summary>The instrument row's own effect of a sub (FUN_140ddfc00 :555-582): the ready effect for 0x7d and 0x80, the play effect
    /// for 0x7e, 0x7f and 0x81; "" when the row has none for it.</summary>
    public static string RowEffect(int sub, string readyEffect, string playEffect) => sub switch
    {
        SubIdle or SubEnsemble => readyEffect ?? "",
        SubNotes or SubScore or SubRemote => playEffect ?? "",
        _ => "",
    };

    /// <summary>StatePlayInstrument::vfunc_4 @0x140dde460 (stateplayinstrumentdata.cpp:227-330): enters state 0x2f at sub 0x7d
    /// and returns the initial ready animation sequence name.</summary>
    public string Enter(int itemId, int instrumentId, InstrumentAnimations anims, Vector3 enterPos)
    {
        Active = true;
        ItemId = itemId;
        InstrumentId = instrumentId;
        InstrumentIdText = instrumentId > 0 ? instrumentId.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        Anims = anims;
        EnterPos = enterPos;
        Sub = SubIdle;
        HasEventMotion = false;
        AnimSpeed = 1.0f;
        LastAnim = anims.Ready ?? "";
        return LastAnim;
    }

    /// <summary>StatePlayInstrument::vfunc_2 @0x140ddf9e0 (stateplayinstrumentdata.cpp:436-454): transitions to <paramref name="sub"/>;
    /// returns the sequence name to play, or null when unchanged / inactive.</summary>
    public string SetSub(int sub)
    {
        if (!Active || Sub == sub) return null;
        Sub = sub;
        HasEventMotion = false;
        LastAnim = Anims.PlayIdle ?? "";
        if (IsPlayingSub(sub)) return LastAnim;
        return PlayStateAnimation(0, null);
    }

    /// <summary>StatePlayInstrument::FUN_140de0410 @0x140de0410 (stateplayinstrumentdata.cpp:591-602): score motion event M&lt;level&gt;.</summary>
    public string OnScoreMotionEvent(int level, int masteryGrade)
    {
        if (!Active) return null;
        HasEventMotion = true;
        if (!IsPlayingSub(Sub)) return null;
        return PlayLevelAnimation(level, masteryGrade);
    }

    /// <summary>StatePlayInstrument::EndOfSequence @0x140ddfae0 -> PlayStateAnimation @0x140de04a0 (stateplayinstrumentdata.cpp:457-461,606-630).</summary>
    public string OnEndOfSequence(int masteryGrade, Func<int, int, int> randomRange) =>
        Active ? PlayStateAnimation(masteryGrade, randomRange) : null;

    /// <summary>StatePlayInstrument::PlayStateAnimation @0x140de04a0 (stateplayinstrumentdata.cpp:606-630).</summary>
    public string PlayStateAnimation(int masteryGrade, Func<int, int, int> randomRange)
    {
        if (!Active) return null;
        switch (Sub)
        {
            case SubIdle:
            case SubEnsemble:
                LastAnim = Anims.Ready ?? "";
                return LastAnim;
            case SubNotes:
            case SubScore:
            case SubRemote:
                if (HasEventMotion) return LastAnim;
                int level = randomRange != null ? randomRange(10, 1) : 1;
                return PlayLevelAnimation(level, masteryGrade);
            default:
                return null;
        }
    }

    /// <summary>StatePlayInstrument::PlayLevelAnimation @0x140de05a0 (stateplayinstrumentdata.cpp:633-658).</summary>
    public string PlayLevelAnimation(int level, int masteryGrade)
    {
        if (!Active) return null;
        if (level == 0)
        {
            LastAnim = Anims.Ready ?? "";
            return LastAnim;
        }
        string anim = Anims.PlayIdle ?? "";
        if (level == 1) anim = Anims.PlayIdle ?? "";
        else if (level == 2) anim = Anims.PlayLevel1 ?? "";
        else if (level == 3 && masteryGrade >= 2) anim = Anims.PlayLevel2 ?? "";
        else if (level == 4 && masteryGrade >= 3) anim = Anims.PlayLevel3 ?? "";
        else if (level == 5 && masteryGrade >= 4) anim = Anims.PlayLevel4 ?? "";
        LastAnim = anim;
        return anim;
    }

    /// <summary>CInstrumentManager::PlayEvents tempo event (instrumentmanager.cpp:1388-1389): PC::FUN_14165ebb0(tempo / 120.0f).</summary>
    public float SetTempoSpeed(float speed)
    {
        AnimSpeed = speed > 0f ? speed : 1.0f;
        return AnimSpeed;
    }

    /// <summary>CInstrumentManager::OnPerformEnd (instrumentmanager.cpp:1012): resets animation speed to 1.0f.</summary>
    public void ResetAnimSpeed() => AnimSpeed = 1.0f;

    /// <summary>StatePlayInstrument::vfunc_3 @0x140ddf4b0 (stateplayinstrumentdata.cpp:425-432): fall exits to state 5,
    /// displacement &gt; 50 units from entry position exits to state 1.</summary>
    public OwnExit CheckOwnTick(Vector3 currentPos, bool falling)
    {
        if (!Active) return OwnExit.None;
        if (falling) return OwnExit.Fall;
        if (Vector3.Distance(currentPos, EnterPos) > MaxDriftDistance) return OwnExit.Idle;
        return OwnExit.None;
    }

    /// <summary>StatePlayInstrument::vfunc_22 @0x140ddfb10 (stateplayinstrumentdata.cpp:464-471): another sub-state triggers a sync record.</summary>
    public bool RecordDiffers(int recordSub) => Sub != recordSub;

    /// <summary>StatePlayInstrument::vfunc_5 @0x140ddf110 (stateplayinstrumentdata.cpp:333-382): cleans up state and resets speed to 1.0f.</summary>
    public void Exit()
    {
        Active = false;
        ItemId = 0;
        InstrumentId = 0;
        InstrumentIdText = null;
        Sub = 0;
        HasEventMotion = false;
        LastAnim = "";
        EnterPos = default;
        AnimSpeed = 1.0f;
        Anims = default;
    }

    public static bool IsPlayingSub(int sub) => sub is SubNotes or SubScore or SubRemote;
}
