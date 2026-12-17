using System;
using System.Globalization;
using Godot;
using Ms2.Ui;

namespace Ms2Godot;

/// <summary>
/// The local player's StateFishing (0x2d, statefishingdata.cpp:183-557): entered on Fishing mode 0 with the rod item id
/// (m_n10 = 0x75), plays Fishing_Start_A -> Fishing_Idle_A (0x76) -> Fishing_Bore_A/B (0x77) / Fishing_Reel_In_A (0x78) /
/// Fishing_End_A (0x79), faces the fishing guide once it spawns, equips the rod on entry and cleans up unconditionally on
/// every exit path (cancel, skill key, death, hit, portal, field leave, relogin); the move keys steer the float. Zero per-frame allocations.
/// </summary>
public partial class Player
{
    int fishingRodId;
    string fishingRodText;
    int fishingSub;
    bool fishingBoreAlt = true;
    float fishingBoreTimer;
    float fishingBoreDuration = 10f;
    bool fishingFaced;
    double fishingSeqLeft = -1;
    int fishingPlayedSub;

    /// <summary>Current StateFishing sub-state (0x75..0x79; 0 outside StateFishing).</summary>
    public int FishingSub => State == MoveState.Fishing ? fishingSub : 0;
    /// <summary>Equipped rod item id while in StateFishing (m_nRod, StateFishingData::vfunc_1).</summary>
    public int FishingRodId => State == MoveState.Fishing ? fishingRodId : 0;
    /// <summary>Cached decimal rod id string for StateSync m_str70 (zero per-frame alloc).</summary>
    internal string FishingRodSyncText => State == MoveState.Fishing ? fishingRodText : null;

    /// <summary>The move input this frame while in StateFishing (zero outside it): Unk_PCMove's move direction, which
    /// StateFishingFloat::vfunc_8 (@0x140ddc180, statefishingdata.cpp:597-607) gives the float as its move target.</summary>
    public Vector2 FishingSteer { get; private set; }
    /// <summary>StateFishing's held rod model (StateFishing::EquipRod @0x140ddb740, statefishingdata.cpp:464-492); wired by LiveSession.</summary>
    public readonly Ms2.Net.Replay.FishingModels FishingModels = new();
    /// <summary>Guide position in MS2 axes (for StateFishing::vfunc_3 facing, :285-297), null when no guide exists.</summary>
    public Func<System.Numerics.Vector3?> FishingGuidePosition;
    /// <summary>StateFishing::vfunc_5 (@0x140dda770, :228-246): notifies the session that StateFishing was left.</summary>
    public Action FishingStateExited;
    /// <summary>StateFishing::EndOfSequence (@0x140ddac60, :304-338): reports the sub-state whose sequence just ended (0x75, 0x77, 0x79).</summary>
    public Action<int> FishingSequenceEnded;

    /// <summary>
    /// PCBase::vfunc_59(0x2d, new StateFishingData(rodItemId), 0, 0) + StateFishing::vfunc_4 (@0x140dda570,
    /// statefishingdata.cpp:201-222). Refuses while dead or mounted on a ridee without state 0x2d.
    /// </summary>
    public bool EnterFishing(int rodItemId, float boreDurationSec = 10f)
    {
        if (DeadFlag || RideeRefuses(FishingState.StateFishingId) || rodItemId <= 0) return false;
        CancelSkillSequence();
        StopInteractAnim();
        Enter(MoveState.Fishing);
        if (State != MoveState.Fishing) return false;
        fishingRodId = rodItemId;
        fishingRodText = rodItemId.ToString(CultureInfo.InvariantCulture);
        fishingSub = FishingState.SubStart;
        fishingBoreAlt = true;
        fishingBoreTimer = 0f;
        fishingBoreDuration = boreDurationSec > 0f ? boreDurationSec : 10f;
        fishingFaced = false;
        fishingSeqLeft = -1;
        fishingPlayedSub = 0;
        kVel = Vector3.Zero;
        if (!FishingModels.Enter(rodItemId))
        {
            LeaveFishing();
            return false;
        }
        return true;
    }

    /// <summary>CFishingManager::FUN_140cdc9d0 (@0x140cdc9d0, fishingmanager.cpp:1237-1244): sets the fishing sub-state.</summary>
    public void SetFishingSub(int sub)
    {
        if (State != MoveState.Fishing || sub == 0 || fishingSub == sub) return;
        fishingSub = sub;
        if (sub != FishingState.SubIdle) fishingBoreTimer = 0f;
        fishingSeqLeft = -1;
        fishingPlayedSub = 0;
    }

    /// <summary>Leaves StateFishing back to StateIdle (triggers <see cref="FishingExit"/> unconditionally).</summary>
    public void LeaveFishing()
    {
        if (State == MoveState.Fishing) Enter(MoveState.Idle);
    }

    /// <summary>
    /// A hit taken while fishing: PC::vfunc_33 / vfunc_35 (pc.cpp:952, :1075) call the state's vfunc_6, StateFishing::vfunc_6
    /// (@0x140ddb580, statefishingdata.cpp:428-432) puts the own pc in StateIdle (vfunc_59(1)); StateFishing has no flinch
    /// (m_n14 = 0, :185). True when it left.
    /// </summary>
    public bool FishingHit()
    {
        if (State != MoveState.Fishing) return false;
        Enter(MoveState.Idle);
        return true;
    }

    /// <summary>StateFishing::vfunc_5 (@0x140dda770, statefishingdata.cpp:225-259): cleans up rod and notifies session.</summary>
    void FishingExit()
    {
        FishingSteer = Vector2.Zero;
        fishingSub = 0;
        fishingRodId = 0;
        fishingRodText = null;
        fishingBoreTimer = 0f;
        fishingFaced = false;
        fishingSeqLeft = -1;
        fishingPlayedSub = 0;
        FishingModels.Exit();
        FishingStateExited?.Invoke();
    }

    /// <summary>
    /// StateFishing::vfunc_3 (@0x140dda950), vfunc_8 (@0x140ddaf00), vfunc_9 (@0x140ddb010) and EndOfSequence
    /// (@0x140ddac60). Zero per-frame heap allocations. StateFishing::vfunc_6 (:428-432) is the damage exit
    /// (PC::vfunc_33 / vfunc_35, pc.cpp:952, :1075), <see cref="FishingHit"/>; a skill key leaves through vfunc_8's
    /// FUN_1417b9460 (:381, the skill cast).
    /// </summary>
    void FishingUpdate(Vector2 input, float dt)
    {
        FishingSteer = input;
        // StateFishing has no move or jump exit (vfunc_8, :360-382, reads only the bore timer and the skill key) and its vfunc_3
        // moves the pc by zero: the move keys steer the float instead (StateFishingFloat::vfunc_8, :597-607, the session's
        // TickFishingFloat) and the jump key does nothing.
        kVel = Vector3.Zero;
        // StateFishing::vfunc_3 (:268-273): re-equip if the worn fishing gem changed
        if (FishingModels.SyncRod(fishingRodId))
            fishingPlayedSub = 0;
        // StateFishing::vfunc_3 (:274-282): mirror owner's hidden state onto the fishing chair
        FishingModels.SyncHidden(Visual != null && !Visual.Visible);
        // StateFishing::vfunc_3 (:283-298): face the fishing guide once it spawns and rotate the chair to match
        if (!fishingFaced && FishingGuidePosition?.Invoke() is { } guidePos)
        {
            var g = GlobalPosition;
            var feet = new System.Numerics.Vector3(g.X, -g.Z, g.Y);
            float yaw = Ms2.Net.Replay.RemotePcStates.RpsFacing(feet, guidePos);
            FaceRotZ(yaw);
            FishingModels.SetYaw(yaw);
            fishingFaced = true;
        }
        // StateFishing::vfunc_8 (:366-380): idle bore timer (0x76 -> 0x77)
        if (fishingSub == FishingState.SubIdle)
        {
            fishingBoreTimer += dt;
            if (fishingBoreTimer >= fishingBoreDuration)
            {
                fishingSub = FishingState.SubBore;
                fishingBoreTimer = 0f;
                fishingBoreAlt = !fishingBoreAlt;
                fishingPlayedSub = 0;
                fishingSeqLeft = -1;
            }
        }
        else
        {
            fishingBoreTimer = 0f;
        }
        // StateFishing::vfunc_9 (:385-415): play sequence for current sub-state when changed
        if (fishingPlayedSub != fishingSub)
        {
            fishingPlayedSub = fishingSub;
            string anim = FishingState.FishingAnim(fishingSub, fishingBoreAlt);
            PlayFishingSequence(anim);
        }
        // StateFishing::EndOfSequence (:304-338): advance one-shot sub-states 0x75, 0x77, 0x79
        if (fishingSub is FishingState.SubStart or FishingState.SubBore or FishingState.SubEnd && fishingSeqLeft >= 0)
        {
            fishingSeqLeft -= dt;
            if (fishingSeqLeft <= 0)
            {
                int ended = fishingSub;
                fishingSeqLeft = -1;
                fishingSub = FishingState.SubIdle;
                fishingPlayedSub = 0;
                FishingSequenceEnded?.Invoke(ended);
            }
        }
    }

    void PlayFishingSequence(string name)
    {
        bool oneShot = fishingSub is FishingState.SubStart or FishingState.SubBore or FishingState.SubEnd;
        if (string.IsNullOrEmpty(name) || Anims == null || Anim == null)
        {
            fishingSeqLeft = oneShot ? 0 : -1;
            return;
        }
        string key = Anims.Sequence(name);
        if (key == null)
        {
            fishingSeqLeft = oneShot ? 0 : -1;
            return;
        }
        var a = Anim.GetAnimation(key);
        PlaySequence(key, 1f, restart: true);
        fishingSeqLeft = oneShot ? a.Length + Math.Max(blendHold, 0f) : -1;
    }
}
