using Ms2.Net.Replay;

namespace Ms2Godot;

/// <summary>
/// The own pc's vfunc_95 (<see cref="OwnMoveSpeed"/>): every own state that moves by the speed reads it, not the base speed.
/// The states that call vfunc_95: StateWalk::vfunc_3 (statewalk.cpp:207) and its gait (vfunc_9, :356-370), StateSwim::vfunc_3
/// (stateswim.cpp:170) and its gait (vfunc_9, :257), StateSwimDash::vfunc_3 (stateswimdash.cpp:122) and its gait (vfunc_9,
/// :184), StateJump's launch (vfunc_4, statejump.cpp:125) and drift (vfunc_3, :206), StateFall::vfunc_3 (statefall.cpp:154),
/// StateDash::vfunc_3 (state.cpp:1815-1843) and StateSkill's move input (stateskill.cpp:2870).
/// STILL-OPEN: StateCrawl::vfunc_3 (state.cpp:1669) reads it too, and the own pc has no crawl state.
/// </summary>
public partial class Player
{
    /// <summary>The own move-speed rates; the live session gives its own, which the own stat rows feed. Offline it stays at
    /// rate 1.</summary>
    public OwnMoveSpeed MoveSpeed = new();

    /// <summary>vfunc_96 at StateWalk::vfunc_4 / the last gait (m_fSpeed1, statewalk.cpp:103, :367).</summary>
    float walkSpeedRate = 1f, walkScaleRate = 1f;

    /// <summary>vfunc_95 of a base speed: the rate of the body that moves, and on water the own GetAbilityRate(3).</summary>
    float RatedSpeed(float speed) => MoveSpeed.Speed(speed, Mount != null, OnWater,
        Mount == null && OnWater ? RideAbilityRate?.Invoke(OwnMoveSpeed.SwimSpeedAbility) ?? 0f : 0f);
}
