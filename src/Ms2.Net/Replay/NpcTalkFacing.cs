using System.Numerics;

namespace Ms2.Net.Replay;

/// <summary>
/// The talk branch of CNpc::ApplySyncBlock (unit_14108e1e0_npcactorandvibrate.cpp:986-1006) and the look it ends in,
/// PCBase::LookAtPoint / SetLookDirection (pcbase.cpp:1352-1388).
/// </summary>
public static class NpcTalkFacing
{
    /// <summary>StateTalkNpc's phase (m_n10) while a talk is open: the npc plays its talking animation.</summary>
    public const byte Talking = 0x48;
    /// <summary>StateTalkNpc's phase without an open talk: the npc plays its idle animation.</summary>
    public const byte Idle = 0x49;
    /// <summary>The talk state (StateTalk / StateTalkNpc vfunc_1).</summary>
    public const byte TalkState = 0x16;

    /// <summary>What a sync block with a new serial does on the talk branch.</summary>
    public enum Step
    {
        /// <summary>Not the talk branch, or the branch's vfunc_59: the block's state is entered as any other.</summary>
        Enter,
        /// <summary>The block changes nothing more (the branch returns).</summary>
        Keep,
        /// <summary>The npc looks at the local player (LookAtPoint(local player, 0)); the state stays.</summary>
        LookAtPlayer,
        /// <summary>The block changes nothing more; the npc looks at the portal of the quest's summon request (LookAtPoint(target, 0), :989-995).</summary>
        LookAtPortal,
    }

    /// <summary>
    /// A block of <paramref name="state"/> 0x16 on an npc whose current state is <paramref name="current"/> in phase
    /// <paramref name="phase"/> (FUN_14166cc80, the current state's m_n10), with UITalkManager::GetTalking() being
    /// <paramref name="talking"/>: phase 0x49 without a talk returns (:987-997); phase 0x48 with a talk looks at the local
    /// player when the row has lookAtMyPCWhenTalking, and returns either way (:998-1005); else the state is entered again
    /// (vfunc_59). A phase outside the talk state is taken as no talk phase.
    /// With <paramref name="portalSummon"/> (IsPortalSummonRequestActive and its target portal's position not zero) the 0x49 return
    /// with the row's flag looks at that portal instead (:989-995, <see cref="Step.LookAtPortal"/>); state 0x38's own look
    /// (:1007-1014) is <see cref="LooksAtPortalOnSummonState"/>.
    /// </summary>
    public static Step OnBlock(byte state, byte current, byte phase, bool talking, bool lookAtMyPcWhenTalking, bool portalSummon = false)
    {
        if (state != TalkState || current != TalkState) return Step.Enter;
        if (phase == Idle && !talking) return lookAtMyPcWhenTalking && portalSummon ? Step.LookAtPortal : Step.Keep;
        if (phase == Talking && talking) return lookAtMyPcWhenTalking ? Step.LookAtPlayer : Step.Keep;
        return Step.Enter;
    }

    /// <summary>StateSummonPortal's id (statesummon.cpp:837-846): a block of it, with a portal summon request active, looks at the portal.</summary>
    public const byte SummonPortalState = 0x38;

    /// <summary>
    /// The sync block of state 0x38 (:1007-1014): with a portal summon request active (<paramref name="portalSummon"/>, the target
    /// position not zero) and the row's lookAtMyPCWhenTalking flag, the npc looks at the portal; the state is entered as any other.
    /// </summary>
    public static bool LooksAtPortalOnSummonState(byte state, bool lookAtMyPcWhenTalking, bool portalSummon) =>
        state == SummonPortalState && lookAtMyPcWhenTalking && portalSummon;

    /// <summary>StateTalkNpc::vfunc_4 (statetalk.cpp:265-283): the phase entering the talk state sets.</summary>
    public static byte EnterPhase(bool talking) => talking ? Talking : Idle;

    /// <summary>The action entering the talk state with an open talk plays (TALK_IDLE, statetalk.cpp:270).</summary>
    public const int TalkIdleAction = 0x2e;
    /// <summary>The action it plays without a talk, or when the talk action names no sequence of the body (IDLE).</summary>
    public const int IdleAction = 0;

    /// <summary>
    /// The sequence StateTalkNpc::vfunc_4 (statetalk.cpp:265-283) plays on entering the talk state, at speed 1 without force:
    /// with a talk open, vfunc_123(0x2e) (TALK_IDLE), or vfunc_123(0) (IDLE) when that is empty or the body has no such
    /// sequence (HasAnimSequence); without one, vfunc_123(0). <paramref name="actionName"/> is PCBase::vfunc_123 (pcbase.cpp:3494),
    /// the action's name in the npc's action group, drawn anew on each call; <paramref name="hasSequence"/> is the body's lookup.
    /// The idle name is not tested: PlayAnimation of a sequence the body lacks plays nothing.
    /// </summary>
    public static string EnterSequence(bool talking, Func<int, string> actionName, Func<string, bool> hasSequence)
    {
        if (talking)
        {
            string talk = actionName(TalkIdleAction);
            if (!string.IsNullOrEmpty(talk) && hasSequence(talk)) return talk;
        }
        return actionName(IdleAction);
    }

    /// <summary>How the talk state's sequence runs once it has started.</summary>
    public enum Run
    {
        /// <summary>Over and over (the kf's cycle type 0, CYCLE_LOOP).</summary>
        Loop,
        /// <summary>Forward, then back, over and over (cycle type 1, CYCLE_REVERSE).</summary>
        BackAndForth,
        /// <summary>Once, then its last frame stays (cycle type 2, CYCLE_CLAMP).</summary>
        HoldLast,
    }

    /// <summary>
    /// How the sequence StateTalkNpc plays runs for the rest of the talk, by its kf's own cycle type
    /// (NiControllerSequence::CycleType, <paramref name="kfCycle"/>). StateTalkNpc does not override EndOfSequence (State's is
    /// empty, state.cpp:670-673) and its update only moves the actor (vfunc_68 with a zero velocity, statetalk.cpp:285-290), so
    /// nothing plays after it: a looping talk sequence (Talk_A of almost every npc body) goes on until the state changes, and
    /// a clamped one holds its last frame. It does not fall back to the idle sequence.
    /// </summary>
    public static Run TalkRun(int kfCycle) => kfCycle switch { 1 => Run.BackAndForth, 2 => Run.HoldLast, _ => Run.Loop };

    /// <summary>A talk sequence (the TALK_IDLE action's names in table/pcactiondata.xml group 0, Talk_A): runs by
    /// <see cref="TalkRun"/>.</summary>
    public static bool IsTalkSequence(string name) => name != null && name.StartsWith("Talk", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The target yaw (degrees) PCBase::LookAtPoint(<paramref name="target"/>, 0) gives an actor at <paramref name="from"/>,
    /// both in client space: SetLookDirection's kDir = -(target - from), z 0, unit; the matrix columns (kDir x Z, that x Z,
    /// Z); ToEulerAnglesXYZ's z = atan2(m[0][1], m[0][0]) = atan2(fx, -fy) of f = target - from, times 180 / pi;
    /// NormalizeDegrees, taken as [0, 360) (pcbase.cpp:708; the turn wraps the gap, so the range does not change it). A zero
    /// direction gives 0. The npc turns to it at its rotation speed (bTurn 0: no snap).
    /// </summary>
    public static float LookYaw(Vector3 from, Vector3 target)
    {
        float fx = target.X - from.X, fy = target.Y - from.Y;
        if (fx == 0f && fy == 0f) return 0f;
        float deg = MathF.Atan2(fx, -fy) * 180.0f / 3.1415927f;
        deg %= 360f;
        return deg < 0f ? deg + 360f : deg;
    }
}
