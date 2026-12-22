using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// Skill 1 keeps its nonTarget arrow on either data set. The effect a GMS2 arrow row names is Gms2SkillDataTests' and
/// OwnArrowMagicTests'.
/// </summary>
[DataFixture]
public class RcSkillvisArrowEffectTests
{
    [Test]
    [GameData]
    public void TheSkillOneArrowIsUnchanged()
    {
        using var packs = new PackSet(DataSets.Dir());
        var arrow = GameTables.Shared(packs, "en").Skills.GetSkillData(1).GetLevelData(1).Motions[0].Attacks[0].Arrow;
        Assert.That(arrow.IsNonTargetOne, Is.True, "skill 1 <arrow nonTarget=\"1\">");
    }
}
