using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// KMS job 1 keeps jobLevel=1, isLearn=1 for 10000001. The GMS2 learn rows, whose level stays a learn level, are
/// Gms2JobTableTests'.
/// </summary>
[DataFixture]
public class RcG13JobLearnLevelTests
{
    // GMS2: Gms2JobTableTests.TheCodeShapeGivesTheRowsAndTheSubJobsOfTheGroup
    [Test]
    [GameData("kms")]
    public void TheKmsJobKeepsItsLearntSkills()
    {
        using var packs = new PackSet(RcGap.KmsData());
        var j = GameTables.Shared(packs, "en").Skills.Jobs.GetJobData(1);
        Assert.That(j, Is.Not.Null, "kms table/job.xml job 1");
        var s = j.FindSkill(10000001);
        Assert.That(s, Is.Not.Null);
        Assert.That((s.JobLevel, s.IsLearn), Is.EqualTo((1, true)));
    }
}
