using System;

namespace Ms2.Net.Replay;

/// <summary>
/// The swim effects a PC keeps on itself while it swims or idles on water, for any PC (FUN_1417b8370, DynamicCast&lt;PC&gt;):
/// StateSwim's m_nEffect, PC::GetSwimEffectName(0x31) (the run tube or the swim gem's runEffect), and StateIdle's
/// m_nSoundIdle, PC::GetSwimEffectName(0x30) (the idle tube or the gem's idleEffect). Each is started with
/// CEffectService::FUN_1411a49c0 (SetActor at the PC, kept) and stopped at once with FUN_1411a6060.
/// StateSwimDash's m_nEffect, PC::GetSwimEffectName(0x32) (the dash tube or the gem's dashEffect), is kept here too.
/// </summary>
public sealed class SwimEffects
{
    /// <summary>The actions PC::GetSwimEffectName takes here: 0x30 the water idle, 0x31 the swim.</summary>
    public const int IdleAction = 0x30, RunAction = 0x31, DashAction = 0x32;
    /// <summary>The client state ids (gostate.h) and StateIdle's water sub (m_n10 7).</summary>
    public const int StateIdle = 1, StateSwim = 0x1b, WaterIdleSub = 7;

    /// <summary>FUN_1411a49c0 at the PC (SetActor) of PC::GetSwimEffectName(action): the kept effect's id, 0 for none.</summary>
    public Func<int, int> Start;
    /// <summary>FUN_1411a6060: a kept effect stops at once.</summary>
    public Action<int> Stop;
    /// <summary>The scope the kept ids are numbered in (a new field numbers them again); an id of another scope is dropped
    /// unstopped, as the field that held it is gone. Null: one scope.</summary>
    public Func<object> Scope;
    /// <summary>The states' owner is a PC. FUN_1417b8370 (state.cpp:789-792) is DynamicCast&lt;PC&gt;(m_pOwner), which a Ridee
    /// (PCBase only, class id 0x6200045) is not, so a mount's own StateSwim, StateIdle and StateSwimDash start none of these.</summary>
    public bool OwnerIsPc { get; init; } = true;

    int run, idle, dash;
    object runScope, idleScope, dashScope;

    /// <summary>StateSwim m_nEffect, 0 for none.</summary>
    public int RunEffect => run;
    /// <summary>StateIdle m_nSoundIdle, 0 for none.</summary>
    public int IdleEffect => idle;
    /// <summary>StateSwimDash m_nEffect, 0 for none.</summary>
    public int DashEffect => dash;
    /// <summary>The effects started and stopped so far (for the checks).</summary>
    public int Started { get; private set; }
    public int Stopped { get; private set; }

    /// <summary>StateSwim::FUN_1417fb440 (@0x1417fb440, stateswim.cpp:323-335): StopEffect, then the run effect kept as
    /// m_nEffect.</summary>
    public void StartRun()
    {
        StopRun();
        if (!OwnerIsPc) return;
        runScope = Scope?.Invoke();
        run = Start?.Invoke(RunAction) ?? 0;
        Started++;
    }

    /// <summary>StateSwim::StopEffect (@0x1417fb400, stateswim.cpp:313-320).</summary>
    public void StopRun()
    {
        if (run == 0) return;
        if (ReferenceEquals(runScope, Scope?.Invoke())) Stop?.Invoke(run);
        run = 0;
        runScope = null;
        Stopped++;
    }

    /// <summary>StateIdle::StartIdleSound (@0x1417cf260, stateidle.cpp:684-696): StopIdleSound, then the idle effect kept as
    /// m_nSoundIdle.</summary>
    public void StartIdle()
    {
        StopIdle();
        if (!OwnerIsPc) return;
        idleScope = Scope?.Invoke();
        idle = Start?.Invoke(IdleAction) ?? 0;
        Started++;
    }

    /// <summary>StateIdle::StopIdleSound (@0x1417cf210, stateidle.cpp:673-680).</summary>
    public void StopIdle()
    {
        if (idle == 0) return;
        if (ReferenceEquals(idleScope, Scope?.Invoke())) Stop?.Invoke(idle);
        idle = 0;
        idleScope = null;
        Stopped++;
    }

    /// <summary>StateSwimDash::FUN_1417fbec0 (@0x1417fbec0, stateswimdash.cpp:221-233): StopEffect, then the dash effect
    /// kept as m_nEffect.</summary>
    public void StartDash()
    {
        StopDash();
        if (!OwnerIsPc) return;
        dashScope = Scope?.Invoke();
        dash = Start?.Invoke(DashAction) ?? 0;
        Started++;
    }

    /// <summary>StateSwimDash::StopEffect (@0x1417fbe80, stateswimdash.cpp:211-218).</summary>
    public void StopDash()
    {
        if (dash == 0) return;
        if (ReferenceEquals(dashScope, Scope?.Invoke())) Stop?.Invoke(dash);
        dash = 0;
        dashScope = null;
        Stopped++;
    }

    /// <summary>StateSwim::vfunc_4 (@0x1417fa420, stateswim.cpp:93): the run effect starts.</summary>
    public void SwimEntered() => StartRun();

    /// <summary>StateSwim::vfunc_5 (@0x1417fa600, stateswim.cpp:137): StopEffect.</summary>
    public void SwimLeft() => StopRun();

    /// <summary>StateSwim::vfunc_9 (@0x1417fac90, stateswim.cpp:259-260), the path of a PC on no water-running ridee: the
    /// swim sequence's PlayAnimation started it again (the target sequence changed) restarts the run effect.</summary>
    public void SwimPlayed(bool played)
    {
        if (played) StartRun();
    }

    /// <summary>StateIdle::vfunc_4 (@0x1417cd520, stateidle.cpp:177-183): on water (FUN_141675ed0) the idle effect starts
    /// when none runs.</summary>
    public void IdleEntered(bool onWater)
    {
        if (onWater && idle == 0) StartIdle();
    }

    /// <summary>StateIdle::vfunc_5 (@0x1417cd700) and the destructor: StopIdleSound.</summary>
    public void IdleLeft() => StopIdle();

    /// <summary>StateIdle::vfunc_9 (@0x1417cdbb0, stateidle.cpp:344-348), for any PC past the fall test: a sub other than 7
    /// with the idle effect running stops it and ends the frame there (true: the sub's sequence is not played this frame).</summary>
    public bool IdleSubLeft(int sub)
    {
        if (sub == WaterIdleSub || idle == 0) return false;
        StopIdle();
        return true;
    }

    /// <summary>StateIdle::PlayBoreWaitAnimation (@0x1417ceab0, stateidle.cpp:592-596), sub 7's frame: the water idle
    /// sequence started again (the target sequence changed) stops the idle effect, then one starts when none runs.</summary>
    public void WaterIdlePlayed(bool played)
    {
        if (played) StopIdle();
        if (idle == 0) StartIdle();
    }

    /// <summary>
    /// The current state's vfunc_29 for a gem put on (CSceneStateGame::OnBadgeEquip mode 0, scenestategame.cpp:11026-11027,
    /// after PCGemEquip::EquipItem) when the gem is a swim gem (dynamic_cast&lt;CGemSwim&gt;): StateSwim::vfunc_29
    /// (@0x1417fb160, stateswim.cpp:291-300) restarts the run effect, StateIdle::vfunc_29 (stateidle.cpp:736-746) in sub 7
    /// stops the idle effect (the next frame's PlayBoreWaitAnimation starts it again). A gem taken off (vfunc_30) is State's
    /// empty one.
    /// </summary>
    public void SwimGemEquipped(int state, int sub)
    {
        if (state == StateSwim) StartRun();
        else if (state == StateIdle && sub == WaterIdleSub) StopIdle();
    }

    /// <summary>The PC is freed: StateSwim::~StateSwim (stateswim.cpp:85), StateIdle::~StateIdle (stateidle.cpp:162) and
    /// StateSwimDash::~StateSwimDash (stateswimdash.cpp:86-89).</summary>
    public void Free()
    {
        StopRun();
        StopIdle();
        StopDash();
    }
}
