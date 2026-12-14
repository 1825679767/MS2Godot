namespace Ms2.Ui.Skills;

/// <summary>
/// The gates of a damage record's parts on its target, for the records the magic service hands to a PC or npc at the packet
/// (OnSkillDamage modes 1, 3, 5 and 6). Each part is a different function of the client, with its own gate:
/// - the record is built (<see cref="Built"/>): CDamageRecord::Init (@0x14175a610, skillrecord.cpp:465) and
///   CSplashDamageRecord::Init (@0x14175b1c0, :677) fail for a skill or level the table lacks, and a mode 5 packet needs its
///   region skill object (OnRegionSkillDamage, scenestategame.cpp:7783-7785); a failed one ends the handler for the packet
///   (:5624-5626, :5743, :7784);
/// - the target's hit function runs (<see cref="Runs"/>): CMagicService::FUN_14146b440 (@0x14146b440, magicdata.cpp:2736)
///   returns before vf33_Hit when the cast record has no hits (m_arrB0, filled by AddDamage); FUN_14146bc20 (dot, :2834)
///   and FUN_14146bc80 (splash, :2844) call vf34 / vf35 with no such test. PC::vfunc_33 / 34 / 35 (pc.cpp:885-1088) and
///   CNpc::vfunc_33 / 34 / 35 (unit_14108e1e0_npcactorandvibrate.cpp:1840-1990) play the invoke effects, reaction, hit
///   sound, vibrate, death and vfunc_113 there with no HasDamage test;
/// - its damage part (<see cref="Damages"/>): PCBase::FUN_141671c20 (pcbase.cpp:3922-3929) and OnSplashDamageRecord (:3970)
///   need the attack's HasDamage (skillattackdata.cpp:384) and a hit before vfunc_112 (the bars, the kill count) and the
///   numbers; OnDotDamageRecord (:3958) has no such test.
/// Every hit function runs at the packet: both callers of FUN_14146b440 pass bTracked 1 (`mov r8d,1` at 0x14171d51e in the
/// mode 1 handler FUN_14171cdf0, scenestategame.cpp:5650; at 0x14145fa61 in CMagic::FUN_14145f570, magicdata.cpp:1055), so
/// its m_mapCasts wait for a magic model that is not ending (magicdata.cpp:2751-2766) is never taken, and the dot and
/// splash calls have no wait. Its other test, the target being an object of the field (FindObjectById of m_nCasterId, the
/// packet's per-target id), is the caller's lookup of the target.
/// </summary>
public static class HitRecordGate
{
    /// <summary>Whether the packet builds its records (else the handler returns for every target): a dot always (its Init
    /// reads no table), a cast or splash when its skill has the level (<paramref name="hasLevel"/>), a region skill's when
    /// its region object is known and its skill has the level.</summary>
    public static bool Built(Ms2.Net.Packets.SkillDamage d, System.Func<int, (int Skill, short Level)?> region,
        System.Func<int, int, bool> hasLevel)
    {
        switch (d.Mode)
        {
            case 3: return true;
            case 1:
            case 6: return hasLevel(d.SkillId, d.Level);
            case 5: return region?.Invoke(d.RegionId) is { } r && hasLevel(r.Skill, r.Level);
            default: return false;
        }
    }

    /// <summary>Whether the target's hit function (vfunc_33 / 34 / 35) runs for a record with <paramref name="hits"/> hits:
    /// only a cast's skips an empty record.</summary>
    public static bool Runs(int mode, int hits) => mode != 1 || hits > 0;

    /// <summary>Whether the record's damage part (vfunc_112, the kill count, the numbers) runs: a dot's always, a cast's or
    /// splash's when its attack has damage and the record a hit.</summary>
    public static bool Damages(int mode, SkillAttackDamage attack, int hits) =>
        mode == 3 || (hits > 0 && attack is { HasDamage: true });
}
