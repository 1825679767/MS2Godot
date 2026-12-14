namespace Ms2.Ui.Skills;

/// <summary>
/// StateSkill's continue loop (stateskill.cpp): a continue skill (&lt;kinds continue&gt;, m_bContinue) whose sequence has the
/// "loopstart" and "loopend" text keys plays its loop again while one of its keys is held, each round sent as a mode 3
/// (CSkillRecord::SendSkill) with its own cooldown.
/// </summary>
public sealed class SkillLoop
{
    /// <summary>m_bA5: the hold check may still run; set at the enter, cleared when a held skill cannot be cast.</summary>
    public bool Active;
    /// <summary>m_bCharging: a key of the skill is held inside the loop; the next loopend plays the loop again.</summary>
    public bool Charging;
    /// <summary>m_bLoop: sent with the mode 2 sync. Only the charging skill paths (<see cref="Release"/>,
    /// <see cref="OnChargingAttack"/>, <see cref="OnAttackPoint"/>, <see cref="OnChargingCombo"/>) and
    /// <see cref="EndOfSequence"/> set it.</summary>
    public bool Loop;
    /// <summary>m_nRepeat: the rounds left that play without a held key (<see cref="StartSequence"/>).</summary>
    public int Repeat;
    /// <summary>m_fChargeTime: 0 from the enter and each loopstart until the loopend; the hold check runs only while 0.</summary>
    public float ChargeTime;
    /// <summary>m_b117: inside the loop (loopstart seen, loopend not yet).</summary>
    public bool InLoop;
    /// <summary>m_fLoopStart / m_fLoopEnd: the text keys' times; m_fSpeed: the motion speed of the last round.</summary>
    public float LoopStart, LoopEnd, Speed = 1f;
    /// <summary>m_n138: the tick of the last loopstart; m_n134: the loop's length in ms.</summary>
    public uint LoopStartTick;
    public uint LoopMs;
    /// <summary>m_nChargeTick: how late the last loopend (past the loop's length), "charging_combo", "combo" or "selfcombo" key
    /// (past its tick) came, less the first 16 ms and at most 50 (<see cref="ClampedElapsedAfter16ms"/>): the next round starts that far into the loop (:935), and the next skill state's
    /// sequence that far in (<see cref="StartOffset"/>). 0 from the ctor (stateskill.cpp:341) and from an exit to another
    /// state (<see cref="LeaveSkillState"/>); the enter (<see cref="Reset"/>) keeps it.</summary>
    public uint ChargeTick;

    public SkillLoop() => Reset();

    /// <summary>StateSkill::vfunc_4 (stateskill.cpp:390-425): the enter's loop fields. m_nChargeTick is not among them: a
    /// skill state entered from a skill state (a chained cast, the next motion's record, a queued cast) keeps the old
    /// state's (<see cref="StartOffset"/>).</summary>
    public void Reset()
    {
        Active = true;
        Charging = false;
        Loop = false;
        Repeat = 0;
        ChargeTime = 0f;
        InLoop = false;
        LoopStart = 0f;
        LoopEnd = 0f;
        Speed = 1f;
        LoopStartTick = 0;
        LoopMs = 0;
    }

    /// <summary>StateSkill::vfunc_5 (stateskill.cpp:564-565): an exit to any state but the skill state (0x10) clears
    /// m_nChargeTick; an exit to the skill state keeps it for the next state's sequence.</summary>
    public void LeaveSkillState() => ChargeTick = 0;

    /// <summary>
    /// AnimActivated (stateskill.cpp:771-772): the state's sequence starts at m_nChargeTick: SetOffset(begin +
    /// FUN_14028d280(m_nChargeTick) / frequency), so its time runs from <see cref="ChargeTick"/> ms of the kf on (the loop
    /// round's offset, :934-937, the same way), in kf seconds. The text keys before it are still thrown in its first update
    /// (NiControllerSequence::ThrowAllTextKeys from 0).
    /// </summary>
    public double StartOffset => ChargeTick * 0.001;

    /// <summary>AnimActivated (stateskill.cpp:766-769): m_nComboTick, m_nSelfComboTick and m_nChargingComboTick, the state's
    /// start tick (m_nStartTick, vfunc_4 :421) plus the key's time at the state's speed in ms (FUN_141b6fe90 at m_fSpeed,
    /// FUN_14028d260: seconds times 1000, truncated).</summary>
    public static uint KeyTick(uint startTick, float keyTime, float speed) =>
        startTick + (uint)(long)(keyTime / speed * 1000.0f);

    /// <summary>TextKeyEvent "combo" when CanChainCombo (stateskill.cpp:1001-1003) and "selfcombo" (:1022-1024): the charge
    /// tick the time past the key's tick (<paramref name="keyTick"/>, <see cref="KeyTick"/>), before FUN_1417ef4a0 and
    /// whether or not a next cast is queued.</summary>
    public void OnComboKey(uint now, uint keyTick) => ChargeTick = (uint)ClampedElapsedAfter16ms(now, keyTick);

    /// <summary>StateSkill::FUN_1417f0940 (stateskill.cpp:2226-2238), the motion's sequence start: m_nRepeat the motion's
    /// loopCount; another player's charging skill gets 0x14 more (<paramref name="otherChargingSkill"/>).</summary>
    public void StartSequence(int loopCount, bool otherChargingSkill = false) =>
        Repeat = loopCount + (otherChargingSkill ? 0x14 : 0);

    /// <summary>vfunc_8 :649: the hold check runs while m_bA5, for a continue skill, and while m_fChargeTime is 0.</summary>
    public bool HoldCheckRuns(SkillData s) => Active && s != null && s.Continue && SkillCooltimes.NearlyZero(ChargeTime);

    /// <summary>
    /// StateSkill::vfunc_8 @0x1417e6990 (stateskill.cpp:649-694), once <see cref="HoldCheckRuns"/>: m_bCharging off, then
    /// with a key held (<paramref name="held"/>: a key of the skill's origin id is down, CKeyTable::FUN_14142c6c0 then
    /// IsKeyDown) and the sequence's loop keys (<paramref name="hasLoopKeys"/>): a charging skill (m_b111) charges while
    /// repeats are left; another charges when it can be cast (<paramref name="castable"/>, FUN_141765a70), and one that
    /// cannot stops the hold check for the rest of the state (m_bA5 off).
    /// </summary>
    public void Hold(bool held, bool hasLoopKeys, bool chargingSkill, bool castable)
    {
        Charging = false;
        if (!held) return;
        if (chargingSkill)
        {
            if (hasLoopKeys) Charging = Repeat > 0;
        }
        else if (castable)
        {
            if (hasLoopKeys) Charging = true;
        }
        else Active = false;
    }

    /// <summary>
    /// TextKeyEvent "loopstart" (stateskill.cpp:844-868): inside the loop; outside m_bLoop the loop's start time, a zero
    /// m_fChargeTime (the hold check runs again) and the tick. Its m_b112 clear (:864) is outside m_bLoop, where m_b112 is
    /// never up (<see cref="Release"/>). The record's loop effect (FUN_1417598e0) is the caller's.
    /// </summary>
    public void OnLoopStart(float loopStartKey, uint now)
    {
        InLoop = true;
        if (Loop) return;
        LoopStart = loopStartKey;
        ChargeTime = 0f;
        LoopStartTick = now;
    }

    /// <summary>
    /// TextKeyEvent "loopend" (stateskill.cpp:869-905): m_fChargeTime the event's time, out of the loop; while charging or a
    /// repeat is left, the next round: a repeat used, m_bCharging off, the motion speed, the loop's length
    /// (FUN_14028d260: seconds times 1000, truncated) and the charge tick (<see cref="ClampedElapsedAfter16ms"/> of the time
    /// since the loopstart, at most the length less 5, an unsigned compare). True when a next round starts.
    /// </summary>
    public bool OnLoopEnd(float eventTime, float loopEndKey, float speed, uint now)
    {
        ChargeTime = eventTime;
        InLoop = false;
        if (!Charging && Repeat <= 0) return false;
        if (Repeat > 0) Repeat--;
        Charging = false;
        InLoop = true;
        Speed = speed;
        LoopEnd = loopEndKey;
        LoopMs = (uint)(long)((LoopEnd - LoopStart) / Speed * 1000.0f);
        ChargeTick = (uint)ClampedElapsedAfter16ms(now - LoopStartTick, LoopMs);
        if (LoopMs - 5u < ChargeTick) ChargeTick = LoopMs - 5u;
        return true;
    }

    /// <summary>What <see cref="Sync"/> plays: nothing, the loop again from its start, or the sequence from its
    /// "charging_attack" key.</summary>
    public enum SyncStep { None, Loop, ChargingAttack }

    /// <summary>
    /// StateSkill::FUN_1417ec630 @0x1417ec630 (stateskill.cpp:1419-1480), from OnSkillSync for the running cast
    /// (scenestategame.cpp:3398-3401): m_bCharging the packet's charge flag; charging after a loopend (m_fChargeTime above
    /// 0, :1426) the attack index (the caller's), m_fChargeTime and m_bCharging cleared and inside the loop (m_b117, :1442-1445),
    /// the loop played again from m_fLoopStart; not charging, the start flag outside m_bLoop plays the sequence from its
    /// "charging_attack" key (<paramref name="chargingAttackKey"/>, FUN_141b6fe90 at 1: the sequence's length without the
    /// key, util.cpp:806-807), m_bLoop on, m_bCharging off, no repeat left and the loop's start that key (:1473-1477). Its
    /// m_b112 clear (:1474) is the caller's (the window's <see cref="SkillFollow.Window.Ended"/>).
    /// </summary>
    public SyncStep Sync(bool charge, bool start, float chargingAttackKey)
    {
        Charging = charge;
        if (charge)
        {
            if (ChargeTime <= 0f) return SyncStep.None;
            ChargeTime = 0f;
            Charging = false;
            InLoop = true;
            return SyncStep.Loop;
        }
        if (Loop || !start) return SyncStep.None;
        Loop = true;
        Charging = false;
        Repeat = 0;
        LoopStart = chargingAttackKey;
        return SyncStep.ChargingAttack;
    }

    /// <summary>
    /// StateSkill::vfunc_8 @0x1417e6990 (stateskill.cpp:698-722), after the hold check: a charging skill (m_b111) outside
    /// m_bLoop whose cast key (the record's m_nA4, <paramref name="keyHeld"/>) is up is released: m_bCharging off, no repeats
    /// left; unless the skill sets disableChargingAttackSkipFrame the sequence skips to its "charging_attack" key
    /// (<paramref name="chargingAttackKey"/>, FUN_141b6fe90 at speed 1: the sequence's length without the key), m_bLoop on, out
    /// of the loop (m_b117) and the loop's start that key. True when released: the frame returns before SendChargeState (and
    /// with disableChargingAttackSkipFrame every later frame too, m_bLoop staying off). <paramref name="seek"/>: the sequence
    /// skips. Its m_b112 clear (:716) is not kept: every m_b112 set (charging_combo :952, EndOfSequence :1066, FUN_1417efef0
    /// :3237) also sets m_bLoop, and only the enter and the sequence start clear m_bLoop, so m_b112 is never up here.
    /// </summary>
    public bool Release(bool chargingSkill, bool keyHeld, bool disableSkipFrame, float chargingAttackKey, out bool seek)
    {
        seek = false;
        if (!chargingSkill || Loop || keyHeld) return false;
        Charging = false;
        Repeat = 0;
        if (disableSkipFrame) return true;
        Loop = true;
        InLoop = false;
        LoopStart = chargingAttackKey;
        seek = true;
        return true;
    }

    /// <summary>TextKeyEvent's charging skill test (stateskill.cpp:947, :982, :992): m_b111, outside m_bLoop, no repeat left.</summary>
    bool ChargeOpen(bool chargingSkill) => chargingSkill && !Loop && Repeat == 0;

    /// <summary>TextKeyEvent "charging_attack" (stateskill.cpp:990-997): a charging skill's attack starts, m_bLoop on, out of the
    /// loop.</summary>
    public void OnChargingAttack(bool chargingSkill)
    {
        if (!ChargeOpen(chargingSkill)) return;
        Loop = true;
        InLoop = false;
    }

    /// <summary>TextKeyEvent at the current attack's point (stateskill.cpp:980-987), before FireAttacksAtPoint: a charging
    /// skill's m_bLoop on.</summary>
    public void OnAttackPoint(bool chargingSkill)
    {
        if (ChargeOpen(chargingSkill)) Loop = true;
    }

    /// <summary>
    /// TextKeyEvent "charging_combo" (stateskill.cpp:946-957) with the cast key still held: the charge tick the time past
    /// m_nChargingComboTick (<paramref name="comboTick"/>: the state's start tick plus the key's time at the state's speed in ms,
    /// :769, the speed being GetMotionSpeedScale's attack speed rate; <see cref="ClampedElapsedAfter16ms"/>), m_b112 in the
    /// state's window (<paramref name="w"/>'s <see cref="SkillFollow.Window.Ended"/>), m_bLoop on, out of the loop (m_b117).
    /// True when it was taken: the caller then runs FUN_1417ef4a0 (:955), the chain to the queued next cast
    /// (<see cref="SkillFollow.ChainsNow"/>). From then on m_b112 holds the chain open as the sequence's end does: the "combo"
    /// key no longer chains (CanChainCombo :1725), the queued next cast goes on the per-frame chain (FUN_1417ee120 :2889-2891)
    /// unless it is the same skill (:3138-3141), and the swing cancel may leave (FUN_1417ed7f0 :1541). The chained cast's
    /// sequence starts at the charge tick (<see cref="StartOffset"/>).
    /// </summary>
    public bool OnChargingCombo(bool chargingSkill, bool keyHeld, uint now, uint comboTick, ref SkillFollow.Window w)
    {
        if (!ChargeOpen(chargingSkill) || !keyHeld) return false;
        ChargeTick = (uint)ClampedElapsedAfter16ms(now, comboTick);
        w.Ended = true;
        Loop = true;
        InLoop = false;
        return true;
    }

    /// <summary>EndOfSequence @0x1417e9130 (stateskill.cpp:1056-1060): the sequence's end does not end the state while
    /// charging or with a repeat left.</summary>
    public bool HoldsEnd => Charging || Repeat > 0;

    /// <summary>EndOfSequence @0x1417e9130 (stateskill.cpp:1054-1070) for the target sequence: false while it holds the end
    /// (<see cref="HoldsEnd"/>, :1056-1060), else m_bLoop on (:1066) and true; the caller sets the window's flags (m_b116,
    /// m_b49, m_b112), m_b48, m_nAttack 0 and m_fStartTime (:1062-1068).</summary>
    public bool EndOfSequence()
    {
        if (HoldsEnd) return false;
        Loop = true;
        return true;
    }

    /// <summary>
    /// The sequence's text keys reach TextKeyEvent one at a time in time order (NiActorManager's text key callbacks): the
    /// earliest of the skill state's keys (<paramref name="loopStart"/>, <paramref name="chargingCombo"/>, the current attack's
    /// <paramref name="point"/>, <paramref name="chargingAttack"/>, <paramref name="loopEnd"/>; below 0 = none) after
    /// <paramref name="after"/> and not after <paramref name="upTo"/>; -1 when none.
    /// </summary>
    public static double NextTextKey(double after, double upTo, double loopStart, double chargingCombo, double point,
        double chargingAttack, double loopEnd)
    {
        double t = -1;
        Earlier(ref t, loopStart, after, upTo);
        Earlier(ref t, chargingCombo, after, upTo);
        Earlier(ref t, point, after, upTo);
        Earlier(ref t, chargingAttack, after, upTo);
        Earlier(ref t, loopEnd, after, upTo);
        return t;
    }

    /// <summary>The time the own key walk (HudScene.OwnKeys) takes next of its three lists' next keys: the text keys'
    /// <paramref name="text"/> (<see cref="NextTextKey"/>), the combo keys' <paramref name="combo"/>
    /// (<see cref="SkillFollow.ComboKeys.Next"/>) and the tag keys' <paramref name="tag"/>
    /// (Ms2.Net.Replay.SkillTagEffects.Keys.Next), each -1 for none; the earliest, -1 when none is left. Every list whose next
    /// key is at that time is taken at it.</summary>
    public static double FirstKey(double text, double combo, double tag)
    {
        double t = text < 0 ? combo : combo < 0 ? text : Math.Min(text, combo);
        if (tag >= 0 && (t < 0 || tag < t)) t = tag;
        return t;
    }

    static void Earlier(ref double t, double k, double after, double upTo)
    {
        if (k >= 0 && Ms2.Net.Replay.TextKeyPass.Crossed(after, upTo, k, false) && (t < 0 || k < t)) t = k;
    }

    /// <summary>StateSkill::ClampedElapsedAfter16ms @0x1417f1a10 (stateskill.cpp:1611): the time past the first 16 ms, at most
    /// 50; 0 when <paramref name="now"/> is not after <paramref name="start"/>.</summary>
    public static int ClampedElapsedAfter16ms(uint now, uint start)
    {
        uint e = now > start ? now - start : 0;
        return (int)(e > 16 ? (e - 16 > 50 ? 50 : e - 16) : 0);
    }

    /// <summary>
    /// StateSkill::FUN_1417f16f0 @0x1417f16f0 (stateskill.cpp:1622): a continue round's cooldown, the loop's length at the
    /// state's speed less the charge tick, not below 0. 0 also for a skill that is not continue (the caller sets none then).
    /// </summary>
    public static float RoundCooldown(float loopStartKey, float loopEndKey, float speed, uint chargeTick)
    {
        float left = (loopEndKey - loopStartKey) / speed;
        float tick = chargeTick * 0.001f;
        return left - tick < 0f ? 0f : left - tick;
    }
}

/// <summary>
/// StateSkill's m_nStartTick and the combo ticks AnimActivated counts from it (stateskill.cpp:767-769): the state's enter takes
/// the tick (vfunc_4 :421) and the sequence's activation the ticks. A loop round's restart (loopend :932-941, the queued
/// charged press FUN_1417f11d0 :1600-1607) forces the sequence again and updates the actor manager, which activates it
/// (AnimActivated runs there, the callbacks not queued outside the scene's update, AnimationCallbackManager queue mode 0):
/// the ticks count from the m_nStartTick of the round before, and only then is m_nStartTick the restart's tick.
/// </summary>
public sealed class SkillStartTicks
{
    /// <summary>m_nStartTick.</summary>
    public uint StartTick;
    /// <summary>m_nComboTick, m_nSelfComboTick, m_nChargingComboTick.</summary>
    public uint Combo, SelfCombo, ChargingCombo;

    /// <summary>vfunc_4 (:421): the state's enter.</summary>
    public void Enter(uint now) => StartTick = now;

    /// <summary>AnimActivated (:767-769) at the state's speed m_fSpeed; a key the sequence lacks is -1 here.</summary>
    public void Activate(float comboKey, float selfComboKey, float chargingComboKey, float speed)
    {
        Combo = SkillLoop.KeyTick(StartTick, comboKey, speed);
        SelfCombo = SkillLoop.KeyTick(StartTick, selfComboKey, speed);
        ChargingCombo = SkillLoop.KeyTick(StartTick, chargingComboKey, speed);
    }

    /// <summary>A loop round's restart: the activation, then m_nStartTick = GetTickCountMs2() (:941, :1607).</summary>
    public void Restart(uint now, float comboKey, float selfComboKey, float chargingComboKey, float speed)
    {
        Activate(comboKey, selfComboKey, chargingComboKey, speed);
        StartTick = now;
    }
}
