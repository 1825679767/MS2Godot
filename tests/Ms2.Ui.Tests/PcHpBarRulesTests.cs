using Ms2.Ui.Hud;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>Another player's head bar under PvP (UIHpBar::Entity of a PC, uihpbar.cpp; PC::vfunc_80, pc.cpp:2757).</summary>
[DataFixture]
public class PcHpBarRulesTests
{
    [Test]
    public void APointOrAHostilePcGetsABarWithoutAParty()
    {
        Assert.That(PcHpBarRules.Makes(partyGauge: true, hasPoint: false, partyMember: false, hostile: false), Is.False, "a stranger: none");
        Assert.That(PcHpBarRules.Makes(true, hasPoint: true, partyMember: false, hostile: false), Is.True, "a PvP point");
        Assert.That(PcHpBarRules.Makes(true, false, false, hostile: true), Is.True, "hostile on a pk field");
        Assert.That(PcHpBarRules.Makes(true, false, partyMember: true, false), Is.True);
        Assert.That(PcHpBarRules.Makes(partyGauge: false, true, true, true), Is.False, "the +0xc option gates every PC's bar");
    }

    [Test]
    public void AHostilePcsBarFollowsTheMonsterOption()
    {
        Assert.That(PcHpBarRules.Gate(partyGauge: false, monsterGauge: true, partyMember: false, hostile: true), Is.True);
        Assert.That(PcHpBarRules.Gate(partyGauge: true, monsterGauge: false, partyMember: true, hostile: true), Is.False,
            "a hostile party member still reads the monster option");
        Assert.That(PcHpBarRules.Gate(true, false, partyMember: true, hostile: false), Is.True);
        Assert.That(PcHpBarRules.Gate(true, true, partyMember: false, hostile: false), Is.False,
            "a teammate with a point outside the party: its bar exists but is not shown");
    }

    [Test]
    public void APointPcShowsAtAnyDistanceUnlessItsBuffsHideIt()
    {
        Assert.That(PcHpBarRules.Hidden(hostile: false, buffHidden: false, rideHidesTag: false, hasPoint: true, inBattle: false, hurt: false, far: true), Is.False);
        Assert.That(PcHpBarRules.Hidden(false, buffHidden: true, false, hasPoint: true, false, false, far: false), Is.True);
        Assert.That(PcHpBarRules.Hidden(false, false, false, hasPoint: false, false, false, far: true), Is.True, "no point, full HP, far");
        Assert.That(PcHpBarRules.Hidden(false, false, false, false, inBattle: true, false, far: true), Is.False);
        Assert.That(PcHpBarRules.Hidden(false, false, false, false, false, hurt: true, far: true), Is.False);
    }

    [Test]
    public void AHostilePcHiddenByItsBuffsHidesEvenInBattle()
    {
        Assert.That(PcHpBarRules.Hidden(hostile: true, buffHidden: true, false, false, inBattle: true, hurt: true, far: false), Is.True);
        Assert.That(PcHpBarRules.Hidden(hostile: false, buffHidden: true, false, false, inBattle: true, hurt: false, far: false), Is.False,
            "a friendly PC's buff hide is not read without a point");
        Assert.That(PcHpBarRules.Hidden(false, false, rideHidesTag: true, hasPoint: true, true, true, false), Is.True);
    }

    [Test]
    public void ACulledOrBuffHiddenActorsBarHidesInTheBase()
    {
        // UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:185-213): the distance, then the culled flag a hide reason sets
        // (a band or bush hide), then the buff list's IsHidden
        Assert.That(PcHpBarRules.BaseHidden(far: false, culled: false, buffHidden: false), Is.False);
        Assert.That(PcHpBarRules.BaseHidden(far: true, culled: false, buffHidden: false), Is.True);
        Assert.That(PcHpBarRules.BaseHidden(far: false, culled: true, buffHidden: false), Is.True, "hidden by a hide reason");
        Assert.That(PcHpBarRules.BaseHidden(far: false, culled: false, buffHidden: true), Is.True, "hidden by its buffs");
        Assert.That(PcHpBarRules.Hidden(false, false, false, false, false, false, far: false, culled: true), Is.True,
            "a PC at full HP and out of battle falls through to the base");
        Assert.That(PcHpBarRules.Hidden(false, buffHidden: true, false, false, false, false, far: false), Is.True,
            "a friendly PC hidden by its buffs, out of battle and at full HP");
        Assert.That(PcHpBarRules.Hidden(false, false, false, false, inBattle: true, false, far: false, culled: true), Is.False,
            "the PC branch shows a PC in battle before the base");
        Assert.That(PcHpBarRules.Hidden(false, false, false, hasPoint: true, false, false, far: false, culled: true), Is.False,
            "a PC with a point shows before the base");
    }

    [Test]
    public void AnObserverPcsBarHidesInTheBaseAndNowhereElse()
    {
        // UIHudEntity::Entity::vfunc_8 (uihudentity.cpp:195-198): action state 0x3f hides in the base; the PC branch's earlier
        // decisions (battle, hurt, a point) still show it first, as the client reads them. Every input combination:
        int n = 0;
        for (int bits = 0; bits < 1 << 8; bits++)
        {
            bool B(int i) => (bits & 1 << i) != 0;
            bool hostile = B(0), buff = B(1), ride = B(2), point = B(3), battle = B(4), hurt = B(5), far = B(6), culled = B(7);
            bool before = PcHpBarRules.Hidden(hostile, buff, ride, point, battle, hurt, far, culled, observer: false);
            bool seen = PcHpBarRules.Hidden(hostile, buff, ride, point, battle, hurt, far, culled, observer: true);
            bool reachesBase = !(hostile && buff) && !ride && !point && !(battle || hurt);
            Assert.That(seen, Is.EqualTo(before || reachesBase), $"bits {bits}");
            n++;
        }
        Assert.That(n, Is.EqualTo(256));
        Assert.That(PcHpBarRules.BaseHidden(far: false, culled: false, buffHidden: false, observer: true), Is.True);
        Assert.That(PcHpBarRules.Hidden(false, false, false, false, false, false, far: false), Is.False, "a PC out of the observer state at full HP");
    }

    [Test]
    public void ThePointPicksTheFrameAndTheRelationTheGauge()
    {
        Assert.That((PcHpBarRules.Rank(true), PcHpBarRules.Rank(false)), Is.EqualTo((100, 1)));
        Assert.That((PcHpBarRules.Friendly(self: false, hostile: true), PcHpBarRules.Friendly(false, false), PcHpBarRules.Friendly(true, true)),
            Is.EqualTo((false, true, true)));
    }

    [Test, GameData]
    public void TheHpBarMovieHasTheFramesTheRulesOpen()
    {
        var d = DataSets.Dir();
        var packs = TestData.Packs(d);
        var movie = Ms2.Swf.SwfMovie.Parse(packs.Read("Resource/Gfx", "uihpbar.gfx"));
        var labels = new System.Collections.Generic.HashSet<string>();
        foreach (var c in movie.Characters.Values) if (c.Timeline != null) foreach (var l in c.Timeline.Labels) labels.Add(l.Name);
        Assert.That(labels, Does.Contain("_rank" + PcHpBarRules.PvpRank).And.Contain("_rank1").And.Contain("friendly").And.Contain("hostile"));
    }

    [Test]
    public void OnASurvivalFieldTheOptionAloneMakesABarAndOnlyAHideReasonTakesItAway()
    {
        Assert.That(PcHpBarRules.Makes(partyGauge: true, false, false, false, survival: true), Is.True, "a stranger has one");
        Assert.That(PcHpBarRules.Makes(partyGauge: false, true, true, true, survival: true), Is.False, "the option off");
        Assert.That(PcHpBarRules.SurvivalHidden(hostile: true, buffHidden: false, hidden: false), Is.False);
        Assert.That(PcHpBarRules.SurvivalHidden(hostile: true, buffHidden: true, hidden: false), Is.True, "a hidden enemy");
        Assert.That(PcHpBarRules.SurvivalHidden(hostile: false, buffHidden: true, hidden: false), Is.False, "a squad mate's buff");
        Assert.That(PcHpBarRules.SurvivalHidden(hostile: false, buffHidden: false, hidden: true), Is.True, "any hide reason");
    }

    [Test]
    public void SurvivalBarsAreLargerAndAMountsBarIsTwiceAsHigh()
    {
        Assert.That(PcHpBarRules.Scale(survival: false, ridee: false), Is.EqualTo((1f, 1f)));
        Assert.That(PcHpBarRules.Scale(false, ridee: true), Is.EqualTo((1f, 1f)));
        Assert.That(PcHpBarRules.Scale(true, false), Is.EqualTo((1.5f, 3f)));
        Assert.That(PcHpBarRules.Scale(true, true), Is.EqualTo((1f, 2f)));
    }
}
