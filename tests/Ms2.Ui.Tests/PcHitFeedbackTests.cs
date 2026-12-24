using System.Xml.Linq;
using Ms2.Formats.Model;
using Ms2.Formats.Pack;
using Ms2.Formats.Text;
using Ms2.Ui.Skills;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// What a hit on a PC shows besides its state: the colour flash (PC::vfunc_33 / vfunc_35 AddColorBoost with DAT_1439f8210,
/// DAT_1439f8214, DAT_1439f8218) and the hit action's random name (PCActionList::RandomIndex, actioncontainer.cpp:146).
/// </summary>
[DataFixture]
public class PcHitFeedbackTests
{
    [Test]
    public void TheFlashRisesToOnePointSevenAndFadesOverATenthOfASecond()
    {
        var b = new ColorBoost();
        b.Add(0f, PcHitFeedback.BoostScale, PcHitFeedback.BoostDuration, PcHitFeedback.BoostAccumRatio);
        Assert.That((b.Update(0f), b.Scale), Is.EqualTo((true, 1.7f)));
        Assert.That(b.Update(0.05f), Is.True);
        Assert.That(b.Scale, Is.EqualTo(1.35f).Within(1e-5f), "half its time left: half its share");
        Assert.That((b.Update(0.2f), b.Scale, b.Count), Is.EqualTo((true, 1f, 0)));
    }

    [Test]
    public void ARecordOfDamageOrOfAGrabbedPcsPushFlashes()
    {
        var plain = new SkillAttackDamage();
        Assert.That(PcHitFeedback.Flashes(plain, -5, HitReaction.StateIdle, false), Is.True, "a total below 0");
        Assert.That(PcHitFeedback.Flashes(plain, 0, HitReaction.StateIdle, false), Is.False, "no damage, no push");
        Assert.That(PcHitFeedback.Flashes(plain, 3, HitReaction.StateIdle, false), Is.False, "a heal");
        Assert.That(PcHitFeedback.Flashes(null, 0, HitReaction.StateGrabTarget, false), Is.False, "no attack");

        // StateGrabTarget (0x2b): a push the hit has in the field and does not grab with, or grabTargetType 2
        var push = new SkillAttackDamage { Push = 1, PushDistance = 10f };
        Assert.That(PcHitFeedback.Flashes(push, 0, HitReaction.StateGrabTarget, false), Is.EqualTo(push.GetPush(false) != 0));
        Assert.That(PcHitFeedback.Flashes(push, 0, HitReaction.StateIdle, false), Is.False, "the push counts only while grabbed");
        var grab2 = new SkillAttackDamage { GrabTargetType = 2 };
        Assert.That(PcHitFeedback.Flashes(grab2, 0, HitReaction.StateGrabTarget, false), Is.True);
        var grab1 = new SkillAttackDamage { GrabTargetType = 1, Push = 1, PushDistance = 10f };
        Assert.That(PcHitFeedback.Flashes(grab1, 0, HitReaction.StateGrabTarget, false), Is.False, "a grab does not push");
    }

    [Test]
    public void TheActionNameIsDrawnByTheRandomNumberModuloTheCount()
    {
        Assert.That(PcHitFeedback.RandomIndex(0, () => 7), Is.EqualTo(-1), "an empty list draws none");
        Assert.That(PcHitFeedback.RandomIndex(1, () => 12345), Is.EqualTo(0));
        Assert.That(PcHitFeedback.RandomIndex(2, () => 0x7fff), Is.EqualTo(1));
        Assert.That(PcHitFeedback.RandomIndex(2, () => 0x7ffe), Is.EqualTo(0));
        var seen = new HashSet<int>();
        var rng = new System.Random(1);
        for (int i = 0; i < 200; i++) seen.Add(PcHitFeedback.RandomIndex(3, () => rng.Next(0x8000)));
        Assert.That(seen.OrderBy(x => x), Is.EqualTo(new[] { 0, 1, 2 }));
    }

    /// <summary>A damage over time flashes by its share of the max hp: nothing under one percent, the full flash from a tenth
    /// on, between them in proportion. A heal never flashes; without a max hp the flash stays the client's.</summary>
    [TestCase(-9, 1000, 0f)]
    [TestCase(-10, 1000, 0.1f)]
    [TestCase(-50, 1000, 0.5f)]
    [TestCase(-99, 1000, 0.99f)]
    [TestCase(-100, 1000, 1f)]
    [TestCase(-5000, 1000, 1f)]
    [TestCase(0, 1000, 0f)]
    [TestCase(500, 1000, 0f)]
    [TestCase(-1, 0, 1f)]
    [TestCase(0, 0, 0f)]
    [TestCase(long.MinValue, long.MaxValue, 1f)]
    public void ADotFlashesByItsShareOfTheMaxHp(long total, long maxHp, float strength) =>
        Assert.That(PcHitFeedback.DotFlashStrength(total, maxHp), Is.EqualTo(strength).Within(1e-5f));

    [Test]
    public void ABiggerDotNeverFlashesLess()
    {
        float last = 0f;
        for (int damage = 0; damage <= 2000; damage++)
        {
            float s = PcHitFeedback.DotFlashStrength(-damage, 10000);
            Assert.That(s, Is.InRange(last, 1f), $"damage {damage}");
            last = s;
        }
        Assert.That(last, Is.EqualTo(1f));
    }

    /// <summary>Every name of every HIT list (pcactiondata.xml, all groups) is drawn by some number, and the pc bodies
    /// have the sequence of each name of group 0 (a PC's group), so a draw never lands on a sequence the body lacks.</summary>
    [Test, GameData]
    public void EveryHitListIsDrawnWholeAndTheBodiesHaveEachName()
    {
        var packs = TestData.Packs(DataSets.Dir());
        var x = PackXml.Parse(packs.Read("Xml", "table/pcactiondata.xml"));
        var bodies = new[] { "male", "female" };
        int lists = 0, names = 0;
        var wrong = new List<string>();
        foreach (var g in x.Root.Elements("group"))
            foreach (var v in g.Elements("v").Where(v => (string)v.Attribute("type") == "HIT"))
            {
                var list = ((string)v.Attribute("names") ?? "").Split(',').Select(n => n.Trim()).ToArray();
                lists++;
                var drawn = Enumerable.Range(0, 0x8000).Select(r => PcHitFeedback.RandomIndex(list.Length, () => r)).Distinct().OrderBy(i => i).ToArray();
                if (!drawn.SequenceEqual(Enumerable.Range(0, list.Length))) wrong.Add($"group {(string)g.Attribute("groupID")}: draws {string.Join(",", drawn)}");
                if ((string)g.Attribute("groupID") != "0") continue;
                foreach (var n in list)
                {
                    names++;
                    foreach (var body in bodies)
                        if (!BodySequences.Exists(packs, body, n)) wrong.Add($"{body} has no {n}");
                }
            }
        TestContext.Progress.WriteLine($"pc hit lists ({DataSets.Name}): {lists} lists, {names} names in group 0; wrong {wrong.Count}");
        Assert.That(lists, Is.GreaterThan(0));
        Assert.That(wrong, Is.Empty);
    }
}
