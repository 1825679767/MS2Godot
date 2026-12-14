using Ms2.Net.Packets;
using Ms2.Ui.Hud;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The whole skill list behind <see cref="HitRecordGate"/>, in each data set: every attack of every skill level.
/// - A cast record (mode 1) of the attack runs its hit function (invoke effects, reaction, hit sound, vfunc_113) whenever
///   its level exists, and its damage part only when <see cref="DamageNumbers.HasDamage"/> passes, so the two gates agree
///   on every attack, and the attacks with no damage whose invoke effects are not disabled are the ones whose hit now plays.
/// - A splash record (mode 6) of each level is built (CSplashDamageRecord::Init needs the skill and level) and reads the
///   level's motion 0 attack 0 (<see cref="NpcHitSound.RecordAttack"/>); a level without one runs vfunc_35 with no attack.
/// </summary>
[DataFixture]
public class HitRecordGateDataTests
{
    [GameData]
    [DataCase("MS2_DATA")]
    [DataCase("MS2_GMS2_DATA")]
    public void EveryAttackGatesItsDamagePartAsTheNumbersDo(string variable)
    {
        var tables = GameTables.Shared(TestData.Packs(DataSets.Dir()), "en");
        var damage = tables.SkillDamage;
        System.Func<int, int, int, int, SkillAttackDamage> attackOf = damage.Get;
        int levels = 0, attacks = 0, noDamage = 0, noDamageInvoke = 0, splashAttacks = 0, splashNone = 0, wrong = 0;
        var bad = new System.Collections.Generic.List<string>();
        foreach (var id in damage.SkillIds)
        {
            var s = tables.Skills.GetSkillData(id);
            if (s == null) continue;
            for (int level = 0; level <= s.MaxLevelRaw + 1; level++)
            {
                if (!damage.HasLevel((int)id, level)) continue;
                levels++;
                var splash = new SkillDamage { Mode = 6, SkillId = (int)id, Level = (short)level, Motion = 3, AttackPoint = 2 };
                if (!HitRecordGate.Built(splash, null, damage.HasLevel)) { wrong++; bad.Add($"skill {id} level {level}: splash not built"); }
                var splashAttack = NpcHitSound.RecordAttack(splash, null, attackOf);
                if (!ReferenceEquals(splashAttack, damage.Get((int)id, level, 0, 0))) { wrong++; bad.Add($"skill {id} level {level}: splash attack"); }
                if (splashAttack == null) splashNone++; else splashAttacks++;
                var lv = s.GetLevelData(level);
                if (lv == null) continue;
                for (int m = 0; m < lv.Motions.Count; m++)
                    for (int a = 0; a < lv.Motions[m].Attacks.Count; a++)
                    {
                        var attack = damage.Get((int)id, level, m, a);
                        if (attack == null) continue;
                        attacks++;
                        var cast = new SkillDamage { Mode = 1, SkillId = (int)id, Level = (short)level, Motion = (byte)m, AttackPoint = (byte)a };
                        bool built = HitRecordGate.Built(cast, null, damage.HasLevel);
                        bool damages = HitRecordGate.Damages(1, NpcHitSound.RecordAttack(cast, null, attackOf), 1);
                        if (!built || damages != DamageNumbers.HasDamage(cast, damage) || HitRecordGate.Damages(1, attack, 0))
                        {
                            wrong++;
                            if (bad.Count < 20) bad.Add($"skill {id} level {level} motion {m} attack {a}: built {built} damages {damages}");
                        }
                        if (attack.HasDamage) continue;
                        noDamage++;
                        if (AdditionalBuffList.HitInvokeEvent(1, attack) == 1) noDamageInvoke++;
                    }
            }
        }
        TestContext.Progress.WriteLine($"{DataSets.Var}: {levels} skill levels, {attacks} attacks; {noDamage} without damage " +
            $"({noDamageInvoke} play their hit's invoke effects); splash records: {splashAttacks} read an attack, {splashNone} none; {wrong} wrong");
        Assert.That(bad, Is.Empty);
        Assert.That(wrong, Is.EqualTo(0));
        Assert.That(noDamage, Is.GreaterThan(0), "the data has attacks without damage");
        Assert.That(splashAttacks, Is.GreaterThan(0));
    }
}
