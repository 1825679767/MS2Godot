namespace Ms2.Ui.Hud;

/// <summary>
/// The rules of another player's head bar (UIHpBar::Entity of a PC, uihpbar.cpp) that read the PvP state: the PC's point
/// (PC::HasPvPPoint, CPvPInfo::HasPoint) and the local player's relation to it (PC::vfunc_122, true when hostile).
/// </summary>
public static class PcHpBarRules
{
    /// <summary>The frame of a PC with a PvP point (FUN_141992680: m_b0 = m_c4, 100 from the ctor); every other PC's is 1.</summary>
    public const int PvpRank = 100;

    /// <summary>
    /// PC::vfunc_80 (pc.cpp:2758-2772): the bar is made when the status option at +0xc (DisplayPartyHpGauge) is on and the PC
    /// has a PvP point, is a party member (MyPC::FUN_1415278d0) or is hostile; else none.
    /// On a global session's Mushking Royale field (<paramref name="survival"/>) the option alone decides (@gms 0x140b9cc60).
    /// </summary>
    public static bool Makes(bool partyGauge, bool hasPoint, bool partyMember, bool hostile, bool survival = false) =>
        partyGauge && (survival || hasPoint || partyMember || hostile);

    /// <summary>
    /// FUN_1419923f0 (uihpbar.cpp:313-354), read every frame: a hostile PC's bar follows the monster option (+0xe,
    /// DisplayMonsterHpGauge); any other PC's needs a party member and follows the party option (+0xc).
    /// </summary>
    public static bool Gate(bool partyGauge, bool monsterGauge, bool partyMember, bool hostile) =>
        hostile ? monsterGauge : partyMember && partyGauge;

    /// <summary>
    /// UIHpBar::Entity::vfunc_8's PC branch (uihpbar.cpp:184-228) once the gate, the shown flag (m_b8) and the death let the
    /// bar through: true hides it. A hostile PC hidden by its buffs (PCBase::FUN_141674bc0, the buff list's IsHidden) hides;
    /// a ride with nameTagHide hides; a PC with a point shows unless hidden by its buffs; then the battle stance or hp below
    /// max shows; the rest goes to the base (<see cref="BaseHidden"/>).
    /// </summary>
    public static bool Hidden(bool hostile, bool buffHidden, bool rideHidesTag, bool hasPoint, bool inBattle, bool hurt, bool far,
        bool culled = false, bool observer = false)
    {
        if (hostile && buffHidden) return true;
        if (rideHidesTag) return true;
        if (hasPoint) return buffHidden;
        if (inBattle || hurt) return false;
        return BaseHidden(far, culled, buffHidden, observer);
    }

    /// <summary>
    /// The same branch on a global session's Mushking Royale field (@gms 0x140d7cdc0): after the hostile buff test only the hide
    /// reasons count (<paramref name="hidden"/>, PCBase::IsHidden, whichever reason); the mount, the point, the battle stance, the
    /// hp and the distance are not read.
    /// </summary>
    public static bool SurvivalHidden(bool hostile, bool buffHidden, bool hidden) => hostile && buffHidden || hidden;

    /// <summary>What every head bar moves down more on a Mushking Royale field (the entity's vfunc_9, @gms 0x140d7d210).</summary>
    public const float SurvivalRaise = 15;

    /// <summary>The scale a bar's clip is made at (GetHpBarEntity's SetScaleFloat, @gms 0x140d7d450): 1.5 x 3 on a Mushking Royale
    /// field, a mount's own bar 1 x 2 there, else 1 x 1.</summary>
    public static (float X, float Y) Scale(bool survival, bool ridee) => !survival ? (1, 1) : ridee ? (1, 2) : (1.5f, 3);

    /// <summary>
    /// UIHudEntity::Entity::vfunc_8 with n 0 (uihudentity.cpp:185-213), which a PC's and an npc's head bar reach when their
    /// own branch has not decided: true hides. Past the distance (m_54); a PC in the observer state (action state 0x3f,
    /// GetCurStateId, :195-198); culled (GameObject::FUN_14123c660, the m_unk_b0 PCBase::ApplyHideReasons sets through vfunc_23
    /// while any hide reason is, pcbase.cpp:1188-1203); hidden by its buffs (PCBase::FUN_141674bc0). The m_50 test before them
    /// (:187-188, "show") has no input here: m_50 is set only by FUN_140f48da0, whose one caller (uicutscenecinematic.cpp:454)
    /// is the cutscene's chat balloon, whose own vfunc_8 never reaches this one (uichatballoon.cpp:198-210), and the PC and
    /// npc bars never set it; the tombstone bar's m_50 test (uihpbar.cpp:489) reads the same never-set flag.
    /// </summary>
    public static bool BaseHidden(bool far, bool culled, bool buffHidden, bool observer = false) => far || observer || culled || buffHidden;

    /// <summary>FUN_141992680: the frame the bar opens at (vfunc_5 and the ctor only, so a change waits for the next open).</summary>
    public static int Rank(bool hasPoint) => hasPoint ? PvpRank : 1;

    /// <summary>FUN_141992580 (uihpbar.cpp:357-377): m_b4, 1 ("friendly") unless the local player finds the PC hostile (0,
    /// "hostile"); the local PC's own bar is always friendly. vfunc_6 sets the gauge's label when it changes (:159-167).</summary>
    public static bool Friendly(bool self, bool hostile) => self || !hostile;
}
