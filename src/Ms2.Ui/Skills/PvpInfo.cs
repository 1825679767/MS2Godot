namespace Ms2.Ui.Skills;

/// <summary>
/// A PC's CPvPInfo (commonfiles/pvpinfo.cpp): the point, team and mode CPvPInfo::ReadPointTeamMode reads (pvpinfo.cpp:156,
/// from FieldAddUser and Pvp 'd'); the ctor zeroes them.
/// </summary>
public readonly record struct PvpInfo(int Point, byte Team, byte Mode)
{
    /// <summary>Feature 0x10e (WaterGunBattle, pc.cpp:4501).</summary>
    public const int WaterGunFeatureId = 0x10e;

    /// <summary>CPvPInfo::HasPoint @0x140743550: 0 &lt; m_nPoint (PC::HasPvPPoint).</summary>
    public bool HasPoint => 0 < Point;
    /// <summary>CPvPInfo::IsMode1 @0x140743590 (commonfiles/pvpinfo.cpp:48).</summary>
    public bool IsMode1 => Mode == 1;
    /// <summary>CPvPInfo::IsMode2 @0x1407435d0 (commonfiles/pvpinfo.cpp:54).</summary>
    public bool IsMode2 => Mode == 2;
    /// <summary>CPvPInfo::IsMode3 @0x140743610 (commonfiles/pvpinfo.cpp:60).</summary>
    public bool IsMode3 => Mode == 3;
    /// <summary>CPvPInfo::IsMode4 @0x140743650 (commonfiles/pvpinfo.cpp:66).</summary>
    public bool IsMode4 => Mode == 4;
    /// <summary>CPvPInfo::IsOnePunchMode @0x1407436d0 (commonfiles/pvpinfo.cpp:78).</summary>
    public bool IsOnePunchMode => Mode == 5;
    /// <summary>CPvPInfo::IsMode10 @0x140743690 (commonfiles/pvpinfo.cpp:72).</summary>
    public bool IsMode10 => Mode == 10;

    /// <summary>
    /// PC::vfunc_116 (pc.cpp:4490), the PC's team for the hit filter and the interaction kind: the point when it has one, else 1.
    /// For the hide-and-seek sides and water gun battle teams (feature 0x10e), call <see cref="TeamWith"/>.
    /// </summary>
    public int PcTeam => HasPoint ? Point : 1;

    /// <summary>
    /// StateDead::vfunc_4's revive test (@0x1417c2530, statedead.cpp:113-127): a PC with a PvP point revives in place and its
    /// MODEPVP_DEAD entry is the PvP team (m_nTeam); else a field with HasAutoRevivalType1 does, with the entry the constant
    /// ShadowWorldAutoReviveDeadAction (<paramref name="reviveConstant"/>); else the PC dies (DEAD, the tomb).
    /// </summary>
    public bool DiesInPlace(bool fieldAutoRevivalType1, int reviveConstant, out int entry)
    {
        entry = HasPoint ? Team : reviveConstant;
        return HasPoint || fieldAutoRevivalType1;
    }

    /// <summary>
    /// PC::vfunc_116 (pc.cpp:4490-4507): HasPvPPoint takes priority; then a PC in a hide-and-seek game (its HideAndSeek::Info
    /// FUN_14050a490, m_18) is on side 0xc9 for team 1 and 0xca for team 2 (FUN_14050a6a0, m_2c; another team falls through);
    /// otherwise when feature 0x10e (WaterGunBattle) is enabled and the PC's WaterGunBattleInfo flag is true, its water gun team
    /// value is returned; else 1.
    /// </summary>
    public int TeamWith(bool waterGunFeature, bool waterGunFlag, int waterGunValue, bool hideAndSeekInGame = false, int hideAndSeekTeam = 0)
    {
        if (HasPoint) return Point;
        if (hideAndSeekInGame)
        {
            if (hideAndSeekTeam == 1) return HideAndSeekSide1;
            if (hideAndSeekTeam == 2) return HideAndSeekSide2;
        }
        if (waterGunFeature && waterGunFlag) return waterGunValue;
        return 1;
    }

    /// <summary>vfunc_116's hide-and-seek sides: 0xc9 for team 1, 0xca for team 2.</summary>
    public const int HideAndSeekSide1 = 0xc9, HideAndSeekSide2 = 0xca;
}
