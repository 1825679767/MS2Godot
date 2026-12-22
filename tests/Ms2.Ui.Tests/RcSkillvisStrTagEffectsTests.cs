using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The first motion of skill 1: its sequence and attack point on either data set, and the effects its GMS2 row
/// (skill/00/00000001.xml, strTagEffects) hangs on the sequence's text keys.
/// </summary>
[DataFixture]
public class RcSkillvisStrTagEffectsTests
{
    [Test]
    [GameData]
    public void TheSkillOneMotionKeepsItsSequenceAndAttack()
    {
        using var packs = new PackSet(DataSets.Dir());
        var m = GameTables.Shared(packs, "en").Skills.GetSkillData(1).GetLevelData(1).Motions[0];
        Assert.That(m.SequenceName, Is.EqualTo("Attack_01_A"));
        Assert.That(m.Attacks[0].Point, Is.EqualTo("p0"));
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2MotionExposesItsTagEffects()
    {
        using var packs = new PackSet(DataSets.Dir());
        var m = GameTables.Shared(packs, "en").Skills.GetSkillData(1).GetLevelData(1).Motions[0];
        Assert.That(m.TagEffects, Is.EqualTo(new Dictionary<string, string> { ["e0"] = "CH/Weapon/Hand/Eff_Hand_Attack01_Cast_01.xml" }));
    }
}
