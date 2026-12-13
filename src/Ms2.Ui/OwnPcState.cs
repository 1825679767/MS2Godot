namespace Ms2.Ui;

/// <summary>
/// The own PC's current state id as PCBase::GetCurStateId gives it (the state machine's current state, gostate.h ids), for the
/// readers that want the real state rather than the interaction gates' view (<see cref="InteractKey.StateId"/> maps every move
/// other than idle and walk to -1). The hit candidate's state (SkillDamage +0x98, read by the arrow fill's stateHitIgnore filter)
/// is one of them.
/// </summary>
public static class OwnPcState
{
    /// <summary>StateSkill's id (vfunc_59(0x10), HudScene's own cast).</summary>
    public const int StateSkill = 0x10;
    /// <summary>StateRide's id while mounted.</summary>
    public const int StateRide = 0x21;

    /// <summary>
    /// The state id: riding 0x21; a state the server put the PC in (<paramref name="serverState"/> other than the spawn, idle
    /// and walk ids 0, 1, 2) is kept; 0x10 while the own skill state runs; else the move state's own id
    /// (<paramref name="moveStateId"/>: idle 1, walk 2, land 4, fall 5, jump 6, ladder 8, rope 9, dash 20, swim 27, climb 29).
    /// </summary>
    public static int CurStateId(int serverState, bool mounted, bool skillStateRuns, int moveStateId)
    {
        if (mounted) return StateRide;
        if (serverState is not (0 or 1 or 2)) return serverState;
        return skillStateRuns ? StateSkill : moveStateId;
    }

    /// <summary>
    /// Whether the own body's move into idle rests the face. The client rests it at the end of StateIdle::vfunc_4
    /// (@0x1417cd520, FUN_14166f8f0(0, 1), stateidle.cpp:190), and ChangeState runs no vfunc_4 for the state the pc is in
    /// already (statemanager.cpp:296-297). The body's idle stands for the client's StateIdle only when it is the pc's state: a
    /// mounted pc stays in StateRide (<see cref="CurStateId"/>), and while a state the server put the pc in runs
    /// (<see cref="OwnStateExit.Runs"/>: StateStun, StateCrawl, StateTalk ...) the client is in that state, whose frame
    /// moves by gravity only (statestun.cpp:126), so the body's fall, land and idle there enter no StateIdle. That state's
    /// own exit into StateIdle rests the face instead (LiveSession.TickOwnStateExit).
    /// </summary>
    public static bool IdleEntryRestsFace(bool wasIdle, bool mounted, bool serverStateRuns) => !wasIdle && !mounted && !serverStateRuns;

    /// <summary>The water idle's sub id (StateIdle m_n10 7).</summary>
    public const int WaterIdleSub = 7;

    /// <summary>
    /// The own PC's StateIdle m_n10, which FUN_14166cc80 (@0x14166cc80, pcbase.cpp:1214-1217: the state's GetStateId, its m_n10,
    /// state.cpp:587-590) returns: vfunc_4 (@0x1417cd520, stateidle.cpp:170-180) sets 0xc with the RunX flag (FUN_141676b70), else
    /// 1, then 7 on water (FUN_141675ed0); MyPC's frame (stateidle.cpp:300-324) takes a water-running ridee's water as none and
    /// puts 7 back to 1, and sets 7 again on water. On land (<see cref="CraftIdleSub"/>) the cube mode 1 takes 9 and a held
    /// lift 8.
    /// </summary>
    public static int IdleSub(bool runX, bool onWater, bool waterRunner, bool cubeMode1 = false, bool holdsLift = false)
    {
        if (onWater && !waterRunner) return WaterIdleSub;
        return CraftIdleSub(onWater ? 1 : runX ? 0xc : 1, cubeMode1, holdsLift);
    }

    /// <summary>
    /// The land idle's sub id in a craft: StateIdle::vfunc_9 (stateidle.cpp:320-334, MyPC only, State::FUN_1417b84b0) sets 9
    /// in the cube mode 1 (PC::IsCubeMode1; UGC_CRAFT_IDLE "Ugc_Build_A" by FUN_1417ced70, :611-617), else 8 with a held lift
    /// (PC::FUN_141659690; CRAFT_IDLE "BuildMod_Idle_A" by FUN_1417ceca0, :601-608), else puts 8 or 9 back to 1. The id is
    /// what the own sync record carries, so the other players' StateIdle plays the same sequence.
    /// </summary>
    public static int CraftIdleSub(int sub, bool cubeMode1, bool holdsLift) =>
        cubeMode1 ? 9 : holdsLift ? 8 : sub is 8 or 9 ? 1 : sub;

    /// <summary>
    /// MyPC::FUN_141527160 (@0x141527160, mypc.cpp:1873-1882), whether the own PC may enter a call state (the world map's OnTaxi
    /// and TakeTaxi ask it for StateTaxiCall 0x25, the air taxi for StateCashCall 0x2a): only from idle 1, emotion 0xb, emotion
    /// idle 0xf, ride 0x21 and couple emotion 0x3a, and never into 0x25 from the sub state 7 (FUN_14166cc80). A passenger (0x20),
    /// a jump, a swim, a skill, a cast or a call already running refuse. <paramref name="sub"/> -1: the sub state is not known.
    /// </summary>
    public static bool CanEnterCall(int next, int state, int sub)
    {
        if (next == 0x25 && sub == 7) return false;
        return state is 1 or 0xb or 0xf or StateRide or 0x3a;
    }
}
