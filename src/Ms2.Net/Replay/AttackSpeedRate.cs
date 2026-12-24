using System;

namespace Ms2.Net.Replay;

/// <summary>
/// StateSkill::GetMotionSpeedScale @0x1417ec0d0 (stateskill.cpp:1241-1256): the speed a skill state plays its record's motion
/// at. The owner's vfunc_98 of the motion's sequence speed, except for a motion of move type 3
/// (SkillMotionData::FUN_140808000, skillleveldata.cpp:1118-1121), which keeps its sequence speed as is.
/// - A PC (PCBase::vfunc_98 @0x1416718d0, pcbase.cpp:2278-2282): CLua::CalcPcAsiR (@0x140674420, luautil.cpp:492-509) of its
///   current attack speed, stat 0xd of row 2 (FUN_141670a00); calc_pc_asiR of Data/lua/Precompiled.m2d luapack64.o (source
///   lines 107-113) is clip_value(attackSpeed / 100, 0.1, 1.5) * speed (clip_value, lines 83-87: the low bound first, then the
///   high one).
/// - An npc (CNpc::vfunc_98 @0x141090950, unit_14108e1e0_npcactorandvibrate.cpp:809-812): CLua::CalcNpcAsiR (@0x1406745e0,
///   luautil.cpp:510-529) of the npc's current attack speed (stat 0xd); calc_npc_asiR (source lines 117-123) is
///   math.max(attackSpeed / 100 * speed, 0.1).
/// Both hand the stat and the speed to the script as doubles and return the result as a float.
/// The global client's calc_pc_asiR also takes the field's map type (PCBase::vfunc_98 @0x140bafcc0): on map type 14 the high
/// bound is 3 (<see cref="PcCap"/>).
/// </summary>
public static class AttackSpeedRate
{
    /// <summary>The PCBase stat id of the attack speed (PC::vfunc_90's 0x23 block, pc.cpp:1653-1658; the npc stat form's second
    /// value, CNpc::vfunc_90 :2269).</summary>
    public const int AttackSpeedStat = 0xd;
    /// <summary>The motion move type GetMotionSpeedScale leaves at its sequence speed.</summary>
    public const int RawSpeedMoveType = 3;

    /// <summary>The high bound of calc_pc_asiR.</summary>
    public const double HighestPc = 1.5;
    /// <summary>The map type the global script lets the attack speed reach 3 on.</summary>
    public const int FastMapType = 14;

    /// <summary>The high bound of the script of the data: 1.5; 3 for the global one on map type 14.</summary>
    public static double PcCap(bool gms2, int mapType) => gms2 && mapType == FastMapType ? 3 : HighestPc;

    /// <summary>calc_pc_asiR.</summary>
    public static float Pc(long attackSpeed, float sequenceSpeed, double cap = HighestPc)
    {
        double x = (double)attackSpeed / 100;
        if (x < 0.1) x = 0.1;
        if (cap < x) x = cap;
        return (float)(x * sequenceSpeed);
    }

    /// <summary>GetMotionSpeedScale for a PC owner with a motion.</summary>
    public static float Motion(long attackSpeed, float sequenceSpeed, int moveType, double cap = HighestPc) =>
        moveType == RawSpeedMoveType ? sequenceSpeed : Pc(attackSpeed, sequenceSpeed, cap);

    /// <summary>calc_npc_asiR.</summary>
    public static float Npc(long attackSpeed, float sequenceSpeed) =>
        (float)Math.Max((double)attackSpeed / 100 * sequenceSpeed, 0.1);

    /// <summary>GetMotionSpeedScale of an npc's motion with <paramref name="sequenceSpeed"/> and <paramref name="moveType"/>.</summary>
    public static float NpcMotion(long attackSpeed, float sequenceSpeed, int moveType) =>
        moveType == RawSpeedMoveType ? sequenceSpeed : Npc(attackSpeed, sequenceSpeed);
}
