using Godot;
using Ms2Godot.Movement;

namespace Ms2Godot;

/// <summary>
/// The own pc's StateCrawl (state id 3, state.cpp:1640-1743): the crawl action (0x493e5, period) held enters it from the idle
/// (stateidle.cpp:281, off water), the walk (statewalk.cpp:273), the emotion idle (stateemotionidle.cpp:289) and the furniture
/// state (stateusefurnituredata.cpp:303); letting it go stands up (vfunc_8). The remote pc's copy is RemotePcStates' CrawlMove /
/// CrawlFrame / StateTextKey.
/// </summary>
public partial class Player
{
    /// <summary>StateCrawl m_n10: 0x1c crawls (the move key held), 0x1b lies still.</summary>
    int crawlSub = CrawlMoveSub;
    /// <summary>StateCrawl m_bCrawling: between the crawl sequence's begin_crawling and end_crawling keys.</summary>
    bool crawling;

    /// <summary>The crawl action (0x493e5) as this frame's keys hold it (MoveInput.State.Crawl).</summary>
    public bool CrawlHeld;

    public const int CrawlStillSub = 0x1b, CrawlMoveSub = 0x1c;
    const string CrawlMale = "Prostrate_Crawl_A", CrawlFemale = "Prostrate_Crawl_B";
    /// <summary>The crawl's speeds (state.cpp:1722-1725, 0.807 and 0.84 m/s) and the speed off the crawl keys (state.cpp:1667,
    /// 0.0001 m/s), in units.</summary>
    const float CrawlMaleSpeed = 80.7f, CrawlFemaleSpeed = 84f, CrawlCreepSpeed = 0.01f;

    /// <summary>The StateCrawl sub, for the state sync record (SubOf).</summary>
    public int CrawlSub => crawlSub;

    /// <summary>
    /// StateCrawl::vfunc_4 (@0x1417befc0, state.cpp:1640-1646): State::vfunc_4 (the rate 1), the crawl sub, not crawling, the
    /// rest face (FUN_14166f8f0(0, 1)).
    /// </summary>
    void CrawlEnter()
    {
        crawlSub = CrawlMoveSub;
        crawling = false;
        RestFace();
    }

    /// <summary>The crawl key's vfunc_59(3): on a mount PCBase::vfunc_59 hands it to the ridee (pcbase.cpp:1107-1110), which has
    /// no state 3 (ridee.cpp:365-374), so nothing changes. True when the crawl was entered.</summary>
    bool TakeCrawl()
    {
        if (RideeRefuses(3)) return false;
        Enter(MoveState.Crawl);
        return true;
    }

    /// <summary>StateCrawl::vfunc_5 (@0x1417bf020, state.cpp:1650-1656): the crawl sub, the speed back to the run speed (the speed
    /// config's m_f8).</summary>
    void CrawlExit()
    {
        crawlSub = CrawlMoveSub;
        baseSpeed = MoveConfig.RunSpeed;
    }

    /// <summary>
    /// One crawl step. StateCrawl::vfunc_9's state changes (@0x1417bf3f0, state.cpp:1697-1704): on water StateSwim, in the air
    /// past sqrt(3 / g) StateFall, the walk's order (they come first here as in the walk). Then StateCrawl::vfunc_3 (@0x1417bf080,
    /// state.cpp:1660-1674), which runs before the frame's vfunc_8 and so moves by the sub the last one left: nothing while
    /// vfunc_63 is 0 (a state flag held); in the crawl sub the move direction at vfunc_95 while crawling, else at 0.0001 m/s;
    /// the still sub moves by zero. Then StateCrawl::vfunc_8 (@0x1417bf2a0, state.cpp:1678-1693): the crawl key up stands
    /// (StateIdle), else a move direction (FUN_1416749c0) takes the crawl sub and none takes the crawl sub to the still one.
    /// </summary>
    void CrawlUpdate(Vector3 dir, bool hasInput)
    {
        if (OnWater) { Enter(MoveState.Swim); return; }
        if (InAirFor(MoveConfig.WalkFallDelay)) { Enter(MoveState.Fall); return; }
        kVel = crawlSub == CrawlMoveSub && CanAct ? dir * (crawling ? RatedSpeed(baseSpeed) : CrawlCreepSpeed) : Vector3.Zero;
        if (!CrawlHeld) { Enter(MoveState.Idle); return; }
        if (hasInput) crawlSub = CrawlMoveSub;
        else if (crawlSub == CrawlMoveSub) crawlSub = CrawlStillSub;
    }

    /// <summary>
    /// StateCrawl::vfunc_9's sequences (state.cpp:1705-1729): the still sub plays CRAWL_IDLE (0x20) unless a sequence of it plays;
    /// the crawl sub plays Prostrate_Crawl_A, Prostrate_Crawl_B for a female body (GetGender 1), by name at the sequence rate,
    /// and when that name is not the one playing (FUN_14166dc50) first sets the speed to 0.807 or 0.84 m/s.
    /// </summary>
    void CrawlAnimation()
    {
        if (crawlSub == CrawlStillSub)
        {
            if (!Anims.IsActionSequence(ActionAnims.Act.CrawlIdle, CurrentAnim, WeaponPrefix)) PlayAct(ActionAnims.Act.CrawlIdle);
            return;
        }
        bool female = Gender == 1;
        string key = Anims.Played(female ? CrawlFemale : CrawlMale, WeaponPrefix);
        if (key == null || key == CurrentAnim || SkillSequencePlaying()) return;
        baseSpeed = female ? CrawlFemaleSpeed : CrawlMaleSpeed;
        PlaySequence(key, 1f, false);
    }

    /// <summary>
    /// StateCrawl::TextKeyEvent (@0x1417bf760, state.cpp:1734-1743), from PCBase::TextKeyEvent's state manager call
    /// (pcbase.cpp:1041): in a sequence of CRAWL_CRAWLING (0x21, FUN_14166de90) begin_crawling starts the crawl's move and
    /// end_crawling stops it.
    /// </summary>
    void CrawlTextKey(string key)
    {
        if (State != MoveState.Crawl || Anims == null || !Anims.IsActionSequence(ActionAnims.Act.CrawlCrawling, CurrentAnim, WeaponPrefix)) return;
        if (key == "begin_crawling") crawling = true;
        else if (key == "end_crawling") crawling = false;
    }
}
