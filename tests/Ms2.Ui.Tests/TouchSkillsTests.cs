using Ms2.Formats.Pack;
using Ms2.Ui.Skills;
using Ms2.Ui.Touch;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>The touch controls' reading of the skill data (<see cref="TouchSkills"/>), over every job's own skills.</summary>
[DataFixture]
public class TouchSkillsTests
{
    static GameTables Tables() => tables.Value ??= new GameTables(new PackSet(DataSets.Dir()), "en");
    static readonly PerDataSet<GameTables> tables = new();

    static IEnumerable<(int Job, SkillData Skill)> Active(GameTables t) =>
        from j in t.Skills.Jobs.AllJobs
        where j.JobGroupId is >= 10 and <= 110
        from s in j.Skills
        where !s.OutOfTree && s.LearnLevel <= 70 && s.GetRequireLevel(1) <= 70
        let d = t.Skills.GetSkillData(s.SkillId)
        where d is { MainType: not 6 } && d.GetLevelData(1) != null
        select (j.JobGroupId, d);

    [Test, GameData]
    public void EveryAimKindIsReadFromTheJobsSkills()
    {
        var t = Tables();
        var kinds = Active(t).Select(x => TouchSkills.Of(x.Skill, 1, t.MagicPaths)).ToList();
        Assert.That(kinds, Has.Count.GreaterThan(200));
        int N(TouchAim a) => kinds.Count(k => k.Aim == a);
        TestContext.Out.WriteLine(string.Join(", ", Enum.GetValues<TouchAim>().Select(a => $"{a} {N(a)}")));
        Assert.Multiple(() =>
        {
            Assert.That(N(TouchAim.Pick), Is.EqualTo(102));
            Assert.That(N(TouchAim.Face), Is.EqualTo(11));
            Assert.That(N(TouchAim.Move), Is.EqualTo(24));
            Assert.That(N(TouchAim.Channel) + N(TouchAim.Charge), Is.EqualTo(22));
            Assert.That(N(TouchAim.Guide), Is.EqualTo(1));
            Assert.That(N(TouchAim.Ground), Is.GreaterThanOrEqualTo(10));
        });
    }

    [Test, GameData]
    public void OnlyAGroundSkillHasALandingSpotAndItIsAhead()
    {
        var t = Tables();
        Assert.Multiple(() =>
        {
            foreach (var (_, d) in Active(t))
            {
                var k = TouchSkills.Of(d, 1, t.MagicPaths);
                if (k.Aim == TouchAim.Ground) Assert.That(k.Ahead > 0f && k.Ahead <= 1200f && k.Radius > 0f, $"{d.Id}: {k}");
                else Assert.That(k.Ahead == 0f && k.Radius == 0f, $"{d.Id}: {k}");
            }
        });
    }

    [Test, GameData]
    public void ChargesAndChannelsStayHeldAndTheirKeyRepeatsNothingElse()
    {
        var t = Tables();
        Assert.Multiple(() =>
        {
            foreach (var (_, d) in Active(t))
            {
                var use = TouchSkills.Of(d, 1, t.MagicPaths).Use;
                bool held = d.MagicControlEnable == 0 && (d.Continue || d.GetLevelData(1).Combo.ChargingSkill);
                Assert.That(use == TouchUse.Held, Is.EqualTo(held), $"{d.Id}: {use}");
                Assert.That(use, Is.Not.EqualTo(TouchUse.Empty));
            }
        });
    }

    [Test]
    public void NoSkillHasNoAim()
    {
        Assert.That(TouchSkills.Of(null, 1, MagicPathTable.Empty), Is.EqualTo(default(TouchSkill)));
        Assert.That(TouchSkills.Of(new SkillData(), 3, null).Use, Is.EqualTo(TouchUse.Press));
    }
}
