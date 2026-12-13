using Ms2.Formats.Pack;
using Ms2.Formats.World;
using NUnit.Framework;

namespace Ms2.Formats.Tests;

/// <summary>
/// The rows the client's skill preload walks besides the motion effects (CSkillDataTableCli::PreloadSkill, skilldatatablecli.cpp:102-190):
/// each attack's arrow and damage effects, its actionSkill ids (SkillActionSkill::Load, skillleveldata.cpp:293) and
/// actionAdditional ids (SkillActionAdditional::Load :342), and the level's own actionAdditional rows (m_vAdditional, looked up
/// at the exact level as GetLevelData does, skilloverlapcompare.cpp:805-810). KMS skilldata/100.xml and GMS2 skill/10/*.xml carry
/// the same rows; GMS2 writes both id lists as &lt;conditionSkill&gt;, splash="1" for an actionSkill.
/// </summary>
[DataFixture]
public class SkillPreloadRowsTests
{
    [Test]
    [GameData]
    public void TheSnailThrowAttackListsItsArrowEffectsAndItsActionSkill()
    {
        // skill 10000021 level 1: arrow effect, effectRemain, effectDestroy; actionSkill 10000022 level 1
        using var packs = new PackSet(DataSets.Dir());
        var m = new SkillTable(packs).Motion(10000021, 1, 0);
        Assert.That(m, Is.Not.Null);
        Assert.That(m.AttackEffects, Is.EqualTo(new[]
        {
            "CH/Skill/Beginner/Eff_Beginner_SnailThrow_Ball_01.xml",
            "CH/Skill/Beginner/Eff_Beginner_SnailThrow_Remain_01.xml",
            "CH/Skill/Beginner/Eff_Beginner_SnailThrow_Destroy_01.xml",
        }));
        Assert.That(m.ActionSkills, Is.EqualTo(new[] { (10000022, 1) }));
        Assert.That(m.ActionAdditionals, Is.Empty);
    }

    [Test]
    [GameData]
    public void AnAttacksActionAdditionalIsListed()
    {
        // skill 10000001 level 1: the attack's actionAdditional 10000000 level 1 and its damage effectHit
        using var packs = new PackSet(DataSets.Dir());
        var m = new SkillTable(packs).Motion(10000001, 1, 0);
        Assert.That(m, Is.Not.Null);
        Assert.That(m.ActionAdditionals, Is.EqualTo(new[] { (10000000, 1) }));
        Assert.That(m.ActionSkills, Is.Empty);
        Assert.That(m.AttackEffects, Does.Contain("CH/Weapon/Blunt/Eff_Blunt_Hit_01.xml"));
    }

    [Test]
    [GameData]
    public void TheLevelsOwnAdditionalsAreLookedUpAtTheExactLevel()
    {
        // skill 10000051: level 1 names additional 10000051 level 1, level 2 level 2; a level the skill lacks names none
        using var packs = new PackSet(DataSets.Dir());
        var t = new SkillTable(packs);
        Assert.That(t.LevelAdditionals(10000051, 1), Is.EqualTo(new[] { (10000051, 1) }));
        Assert.That(t.LevelAdditionals(10000051, 2), Is.EqualTo(new[] { (10000051, 2) }));
        Assert.That(t.LevelAdditionals(10000051, 99), Is.Empty);
        Assert.That(t.LevelAdditionals(10000021, 1), Is.Empty);
    }
}
