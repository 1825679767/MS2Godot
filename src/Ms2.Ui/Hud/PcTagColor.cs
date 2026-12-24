namespace Ms2.Ui.Hud;

/// <summary>The constant a player's name tag colour comes from (PC::vfunc_53, pc.cpp:4455-4466).</summary>
public enum PcTagColor
{
    /// <summary>NameTagColorPC.</summary>
    Pc,
    /// <summary>NameTagColorMyPC.</summary>
    MyPc,
    /// <summary>NameTagColorPCHostile.</summary>
    Hostile,
    /// <summary>NameTagColorParty.</summary>
    Party,
}

public static class PcTagColors
{
    /// <summary>
    /// PC::vfunc_53's relation colour, set every frame (pc.cpp:4458-4465): the local player's own, else hostile when the local
    /// player's vfunc_122 says so (<see cref="Skills.SkillHit.PcHostile"/>), else party for a member of the local player's party
    /// (FUN_1415278d0), else the plain PC colour. A hostile party member stays hostile: the hostile test comes first.
    /// </summary>
    public static PcTagColor Of(bool self, bool hostile, bool party) =>
        self ? PcTagColor.MyPc : hostile ? PcTagColor.Hostile : party ? PcTagColor.Party : PcTagColor.Pc;
}

public static class PcNameTagRules
{
    /// <summary>
    /// UINameTag::Entity::vfunc_8 (uinametag.cpp:308-335): a player in StateObserver (state 0x3f, :320-324) has no tag, dead
    /// or not; else it ends in UIHudEntity::Entity::vfunc_8(IsDead()) (uihudentity.cpp:185-214), where the culled
    /// (GameObject::FUN_14123c660, a rider counting only with its ridee) and buff-hidden (PCBase::FUN_141674bc0) tests only
    /// count with n 0: a living player's tag hides while culled or hidden by its buffs, a dead one keeps it. The m_50 override
    /// (:187) is set only for a cut scene's balloon (FUN_140f48da0, uicutscenecinematic.cpp:454), never for a name tag; the
    /// m_54 distance (:189) is the caller's range test.
    /// </summary>
    public static bool Hidden(int state, bool dead, bool culled, bool buffHidden) =>
        state == FieldSightBand.StateObserver || (!dead && (culled || buffHidden));

    /// <summary>
    /// The status option that shows a player's name (UINameTag::Entity::FUN_141a60920 @0x141a60920, uinametag.cpp:554-579): the
    /// local player's own tag (exact class MyPC) by DisplayMyName (m_0); another player by DisplayFriendlyName (m_2) while the
    /// local player's PC::vfunc_122 on it is 0, else by DisplayEnemyName (m_3). vfunc_122 decides where the enemy flag applies
    /// (<see cref="Skills.SkillHit.PcHostile"/>): every player on a pk field (CFieldData::GetPkMode) except a party member or one
    /// with pvp on/off set, and off a pk field a player of another team with the same HasPvPPoint (PvP maps, duels, guild war,
    /// hide and seek, water gun). The tag reads it each time it is drawn, so a changed option shows on the next frame.
    /// </summary>
    public static bool NameShown(bool self, bool hostile, Ms2.Formats.Options.GameOption.Status status) =>
        self ? status.DisplayMyName : hostile ? status.DisplayEnemyName : status.DisplayFriendlyName;

    /// <summary>
    /// Whether a player's tag entity is shown (FUN_141a60920's return, uinametag.cpp:566 and :578): FUN_141a60b90 (:594-603) keeps
    /// visibleSymbol = DisplayPlayerSymbol (m_1) in m_7c and visibleName = <see cref="NameShown"/> in m_78, and the tag shows while
    /// either is on. With the name off and the symbol on, NameTag.setData (uinametag.gfx) hides only m_name and m_guild, and setSkin
    /// m_bgSkin, so the symbol (insignia, field property 5 or PvP team mark) stays above the player.
    /// </summary>
    public static bool TagShown(bool self, bool hostile, Ms2.Formats.Options.GameOption.Status status) =>
        NameShown(self, hostile, status) || status.DisplayPlayerSymbol;

    /// <summary>
    /// The tag on a global session's Mushking Royale field (the global client's UINameTag::Entity::vfunc_8 @gms 0x140dfd520): an
    /// observer and a rider whose mount hides it have none; a <paramref name="squadMate"/> (a player of the own party on a squad
    /// field, the own one too) keeps it until the sight band takes it out of view (<paramref name="outOfSight"/>, hide reason 7);
    /// every other actor, npcs included, has one only while it is not hostile. The name options, the distance, and the culled and
    /// buff tests are not read.
    /// </summary>
    public static bool SurvivalShown(int state, bool rideHidesTag, bool squadMate, bool outOfSight, bool hostile) =>
        state != FieldSightBand.StateObserver && !rideHidesTag && (squadMate ? !outOfSight : !hostile);
}
