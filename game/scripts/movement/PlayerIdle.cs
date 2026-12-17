using System;
using Godot;
using Ms2.Ui;
using Ms2Godot.Movement;

namespace Ms2Godot;

/// <summary>
/// The own PC's StateIdle subs that last past a frame (<see cref="OwnIdleSub"/>): MyPC's bore subs 2-5 from the bore timer
/// (StateIdle::UpdateIdleTimers @0x1417cef60) and the equip-change poses 0x4c-0x53 a put-on item sets
/// (UIInventoryDialog::vfunc_26). Both play their sequence until it ends (StateIdle::EndOfSequence), then the stand.
/// The bore pick passes looking = false: the client never turns the head. CBoneRotateManager (PC::vfunc_12 @0x1416515a0)
/// keeps m_bEnabled (+0x18) false (written only by its ctor @0x140a347c0 and by a setter @0x140a34b60 with no caller), and
/// StartMode / LookAtPosition / LookAtEntity and the CHeadEmotionAction ctor @0x1413f9290 have no callers, so
/// IsLooking @0x140a35780 is always 0 (GMS2 the same: ctor 0x140571560, setter 0x140571940 unreferenced).
/// </summary>
public partial class Player
{
    readonly OwnIdleSub idle = new();
    SequencePass idleSeqPass;
    string boreKey;     // the BORE entry's sequence this bore sub started
    Func<int> boreIndex;    // BoreIndex, made once: a method group passed per frame allocates its delegate

    /// <summary>GFxSceneService::FUN_1422b9ea0 (a cutscene / game cinematic sub scene) or GFxManager::FUN_1422ae940
    /// (UICutSceneMovie's flag): no bore pick while true.</summary>
    public Func<bool> IdleBusy;
    /// <summary>FUN_141679120(0x27): rand() % the BORE list's count, -1 for an empty list.</summary>
    public Func<int, int> IdleRandom = n => Random.Shared.Next(n);

    /// <summary>Client::Constants::ChatBalloonDuration (+0x8a0, default 5000 ms) for StateIdle::vfunc_21 talk sub 6.</summary>
    public int ChatBalloonDurationMs = 5000;

    /// <summary>The idle sub that lasts past the frame (bore, talk, or pose), else -1.</summary>
    int HeldIdleSub => idle.IsBore || idle.IsTalk || idle.IsPose ? idle.Sub : -1;

    /// <summary>
    /// PCBase::ShowChatBalloon -> MyPC::vfunc_94(0) (@0x141523010, mypc.cpp:2908-2937) -> StateIdle::vfunc_21(0)
    /// (@0x1417ce5b0, stateidle.cpp:484-490): while in StateIdle (not mounted, no server/skill/interact state), starts
    /// m_timerLeave (ChatBalloonDuration) and enters sub-state 6 (TalkIdle).
    /// </summary>
    public void OnChatSpeak()
    {
        if (State != MoveState.Idle || Mount != null || OnWater && !WaterRunner) return;
        if (ServerStateRuns?.Invoke() == true || StateSequenceHolds || interactAnim != null || SkillSequencePlaying()) return;
        idle.Speak((long)(gameTime * 1000), ChatBalloonDurationMs);
        boreKey = null;
    }

    /// <summary>StateIdle::vfunc_4's sub and timers on the move into idle (stateidle.cpp:166-190); no bore sequence of
    /// the last idle is left.</summary>
    void IdleEntered() { idle.Enter(RunX, OnWater); boreKey = null; }

    /// <summary>
    /// StateIdle::vfunc_8 / vfunc_9's sub rules, then UpdateIdleTimers off water and not mounted. A server state, an own
    /// cast or an interact motion keeps the move state idle here while the client is in another state, where StateIdle's
    /// vfunc_8 and UpdateIdleTimers (stateidle.cpp:222-292, 638-670) do not run: the sub and the timers stay as a new
    /// StateIdle::vfunc_4 leaves them, so the first bore after it needs a full wait.
    /// </summary>
    void IdleTick()
    {
        if (ServerStateRuns?.Invoke() == true || StateSequenceHolds || interactAnim != null || SkillSequencePlaying())
        {
            IdleEntered();
            return;
        }
        idle.Frame(RunX, OnWater, WaterRunner, Craft.CubeMode1, Craft.HoldsLift);
        if (OnWater || Mount != null) return;
        idle.UpdateTimers((long)(gameTime * 1000), InBattle, IdleBusy?.Invoke() == true, false, BoreWaitingTickMs, boreIndex ??= BoreIndex);
    }

    int BoreIndex()
    {
        int n = Anims?.Count(ActionAnims.Act.Bore) ?? 0;
        return n > 0 ? IdleRandom(n) : -1;
    }

    /// <summary>
    /// StateIdle::vfunc_9's bore and pose cases (stateidle.cpp:372-376, :432-453), true when one plays. Bore: unless a BORE
    /// sequence plays, entry sub - 2, else entry 0 (FUN_1417ce820), by name at FUN_1416713c0; its end is sub 1 and the stand.
    /// Pose: the Equip_Change sequence by name at rate 1; its end puts the sub back to 1. A body without the pose's sequence
    /// plays none and the stand stays; its next pass end (EndOfSequence reads no name for the poses) puts the sub back, which
    /// is taken here at once.
    /// </summary>
    bool IdleHeldAnimation()
    {
        if (idle.IsBore)
        {
            if (boreKey != null && boreKey == CurrentAnim)
            {
                if (!idleSeqPass.Ended(Anim)) return true;
                idle.SequenceEnded(true);
                boreKey = null;
                RestFace();     // EndOfSequence -> PlayStandAnimation's FUN_14166f8f0(0, 1) (stateidle.cpp:458-464, :529)
                return false;
            }
            if (SkillSequencePlaying()) return true;
            string key = BoreKey(idle.Sub - OwnIdleSub.BoreFirst) ?? BoreKey(0);
            if (key == null) { idle.SequenceEnded(true); return false; }
            boreKey = key;
            PlaySequence(key, 1f, false);
            idleSeqPass.Start();
            return true;
        }
        if (idle.IsTalk)
        {
            // StateIdle::FUN_1417ce9f0 (@0x1417ce9f0, stateidle.cpp:563-570): action 0x2e (TALK_IDLE) at rate 1.0
            string key = Anims?.Name(ActionAnims.Act.TalkIdle);
            if (key == null) return false;
            if (SkillSequencePlaying()) return true;
            if (key != CurrentAnim) PlaySequence(key, 1f, false);
            return true;
        }
        if (idle.IsPose)
        {
            string key = Anims.Played(OwnIdleSub.PoseName(idle.Sub), WeaponPrefix);
            if (key == null) { idle.SequenceEnded(false); return false; }   // Played is null without the kf in the library
            if (key == CurrentAnim)
            {
                if (!idleSeqPass.Ended(Anim)) return true;
                idle.SequenceEnded(false);
                return false;
            }
            if (SkillSequencePlaying()) return true;
            PlaySequence(key, 1f, false);
            idleSeqPass.Start();
            return true;
        }
        return false;
    }

    /// <summary>The BORE entry's played key, null when the body lacks it (<see cref="ActionAnims.Played"/>).</summary>
    string BoreKey(int index) => Anims.Played(Anims.EntryName(ActionAnims.Act.Bore, index), WeaponPrefix);

    /// <summary>
    /// UIInventoryDialog::vfunc_26 for a put-on item with an ItemPreset (MyPC::vfunc_127): only in the own StateIdle
    /// (GetCurStateId 1: not mounted, no server state, no own skill) with Idle_A the sequence playing (FUN_14166dc50).
    /// </summary>
    public bool OwnEquipPose(int equipSubtype)
    {
        if (State != MoveState.Idle || Mount != null || ServerStateRuns?.Invoke() == true || SkillSequencePlaying() || Anims == null) return false;
        bool idleA = CurrentAnim != null && CurrentAnim == Anims.Sequence("Idle_A");
        return idle.EquipPose(equipSubtype, idleA);
    }
}
