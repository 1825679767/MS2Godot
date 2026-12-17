using System;

namespace Ms2.Ui;

/// <summary>
/// The own PC's StateIdle m_n10 with its timers: the sub the own sync record carries (FUN_14166cc80) and the sequence the own
/// body plays in idle. <see cref="OwnPcState.IdleSub"/> is the stateless part (stand, water, craft, RunX); this adds MyPC's
/// bore subs 2-5 (StateIdle::UpdateIdleTimers @0x1417cef60, stateidle.cpp:638-670) and the equip-change poses 0x4c-0x53
/// (UIInventoryDialog::vfunc_26, uiinventorydialog.cpp:662-686), which last until their sequence ends
/// (StateIdle::EndOfSequence @0x1417ce460, stateidle.cpp:458-482).
/// </summary>
public sealed class OwnIdleSub
{
    public const int Stand = 1, Talk = 6, Water = OwnPcState.WaterIdleSub, Stunt = 0xc;
    public const int BoreFirst = 2, BoreLast = 5;
    public const int PoseCap = 0x4c, PoseBody = 0x4e, PoseGlove = 0x51, PoseMantle = 0x52, PoseShoes = 0x53;

    /// <summary>m_n10.</summary>
    public int Sub { get; private set; } = Stand;

    // CTimer m_timerBore / m_timerLeave: the start (ms) and the period; period 0 is a reset timer (commonfiles/timer.cpp:55-172)
    long boreStart;
    int borePeriod;
    long leaveStart;
    int leavePeriod;

    public bool IsBore => Sub is >= BoreFirst and <= BoreLast;
    public bool IsTalk => Sub == Talk;
    public bool IsPose => IsPoseSub(Sub);
    public static bool IsPoseSub(int sub) => sub is PoseCap or PoseBody or PoseGlove or PoseMantle or PoseShoes;

    /// <summary>
    /// StateIdle::vfunc_4 (@0x1417cd520, stateidle.cpp:166-190): 0xc with the RunX flag (FUN_141676b70), else 1; both timers
    /// reset; 7 on water (FUN_141675ed0).
    /// </summary>
    public void Enter(bool runX, bool onWater)
    {
        Sub = runX ? Stunt : Stand;
        borePeriod = 0;
        leavePeriod = 0;
        if (onWater) Sub = Water;
    }

    /// <summary>
    /// StateIdle::vfunc_21 (@0x1417ce5b0, stateidle.cpp:484-490), called from PCBase::ShowChatBalloon -> MyPC::vfunc_94(0)
    /// (mypc.cpp:2908-2937): starts m_timerLeave with ChatBalloonDuration (<paramref name="delayMs"/>) and switches to sub 6 (Talk).
    /// </summary>
    public void Speak(long nowMs, int delayMs)
    {
        leaveStart = nowMs;
        leavePeriod = Math.Max(delayMs, 0);
        Sub = Talk;
    }

    /// <summary>
    /// The frame's sub rules: vfunc_8 (stateidle.cpp:222-292) takes 0xc with RunX and puts 0xc back to 1 without it; MyPC's
    /// vfunc_9 branch (:300-342) takes a water-running ridee's water as none (FUN_1417075e0), sets 7 on water, else puts 7 back
    /// to 1, then the craft subs (<see cref="OwnPcState.CraftIdleSub"/>: cube mode 1 = 9, a held lift = 8, 8 / 9 back to 1).
    /// </summary>
    public void Frame(bool runX, bool onWater, bool waterRunner, bool cubeMode1, bool holdsLift)
    {
        if (runX) Sub = Stunt;
        else if (Sub == Stunt) Sub = Stand;
        if (onWater && !waterRunner) { Sub = Water; return; }
        if (Sub == Water) Sub = Stand;
        Sub = OwnPcState.CraftIdleSub(Sub, cubeMode1, holdsLift);
    }

    /// <summary>
    /// StateIdle::UpdateIdleTimers (@0x1417cef60, stateidle.cpp:638-670), MyPC only and not while riding (GetRidee), called by
    /// vfunc_8 off water: the battle stance (vfunc_65) resets the bore timer. In sub 1, out of the battle stance and with no
    /// cinematic (<paramref name="busy"/>: GFxSceneService::FUN_1422b9ea0, the cutscene / game cinematic sub scenes, or
    /// GFxManager::FUN_1422ae940, UICutSceneMovie's flag), an expired bore timer with the head not turned to a target
    /// (<paramref name="looking"/>, CBoneRotateManager::IsLooking @0x140a35780, always 0 in the shipped client: its m_bEnabled
    /// is never set and no look action is ever started) picks a BORE entry
    /// (FUN_141679120(0x27) = rand() % count, -1 for none) as sub index + 2, clamped to 2..5, and resets the timer; a timer
    /// not running then starts with BoreWaitingTick (m_delayBore +0xa00). In the else branch (sub != 1, battle, or busy),
    /// an expired m_timerLeave (started by <see cref="Speak"/>, StateIdle::vfunc_21) returns sub to 1 (stateidle.cpp:667-670).
    /// </summary>
    public void UpdateTimers(long nowMs, bool battle, bool busy, bool looking, int delayMs, Func<int> randomIndex)
    {
        if (battle) borePeriod = 0;
        if (Sub == Stand && !battle && !busy)
        {
            if (!looking && borePeriod != 0 && nowMs - boreStart >= borePeriod)
            {
                int n = randomIndex() + BoreFirst;
                Sub = Math.Clamp(n, BoreFirst, BoreLast);
                borePeriod = 0;
            }
            // IsRunning = a period and the time inside it; an expired timer is not running, so it starts again
            if (borePeriod == 0 || nowMs - boreStart >= borePeriod) { boreStart = nowMs; borePeriod = Math.Max(delayMs, 0); }
        }
        else if (leavePeriod != 0 && nowMs - leaveStart >= leavePeriod)
        {
            Sub = Stand;
            leavePeriod = 0;
        }
    }

    /// <summary>
    /// StateIdle::EndOfSequence (stateidle.cpp:458-482) for the own PC: a BORE sequence's end (<paramref name="boreEnded"/>,
    /// FUN_14166de90(0x27)) is sub 1 and the stand; an equip pose's sub goes back to 1 at its sequence's end.
    /// </summary>
    public void SequenceEnded(bool boreEnded)
    {
        if (boreEnded || IsPose) Sub = Stand;
    }

    /// <summary>UIInventoryDialog::vfunc_26's pose by the put-on item's EquipSubtype: cap 0xd, gloves 0x10, mantle 0x12,
    /// shoes 0x11, and the body (FUN_14053d110: 0xe, 0xf, 0x16); 0 for none.</summary>
    public static int PoseOf(int equipSubtype) => equipSubtype switch
    {
        0xd => PoseCap,
        0x10 => PoseGlove,
        0x12 => PoseMantle,
        0x11 => PoseShoes,
        0xe or 0xf or 0x16 => PoseBody,
        _ => 0,
    };

    /// <summary>The pose's sequence name (StateIdle::vfunc_9, stateidle.cpp:432-453), played by name with rate 1.</summary>
    public static string PoseName(int sub) => sub switch
    {
        PoseCap => "Equip_Change_Cap_A",
        PoseBody => "Equip_Change_Body_A",
        PoseGlove => "Equip_Change_Glove_A",
        PoseMantle => "Equip_Change_Mantle_A",
        PoseShoes => "Equip_Change_Shoes_A",
        _ => null,
    };

    /// <summary>
    /// UIInventoryDialog::vfunc_26 (uiinventorydialog.cpp:662-686), fired by MyPC::vfunc_127 (mypc.cpp:~4884) for a put-on item
    /// with an ItemPreset: only with the own PC in StateIdle and Idle_A the sequence playing (FUN_14166dc50; the
    /// WaitingSelect state plays Equip_Change_Idle_A, so it never passes there), the sub of the item's subtype
    /// (FUN_14166cc40 sets the current state's m_n10). True when a pose was set.
    /// </summary>
    public bool EquipPose(int equipSubtype, bool idleAPlaying)
    {
        int pose = PoseOf(equipSubtype);
        if (pose == 0 || !idleAPlaying) return false;
        Sub = pose;
        return true;
    }
}
