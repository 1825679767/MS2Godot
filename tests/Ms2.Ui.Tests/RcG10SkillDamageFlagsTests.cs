using Ms2.Formats.Pack;
using NUnit.Framework;

namespace Ms2.Ui.Tests;

/// <summary>
/// The damage row's IgnoreOptimalHideDamageHitEffect and IgnoreOptimalHideDamageRemainEffect (skillattackdata.cpp:265-266), which
/// keep a hit effect's parts for an owner the optimizer hides (<see cref="Ms2.Ui.Hud.DamageHitEffects"/>). isConstDamageValue,
/// constDamageByTargetSP and damageEventDisable are not kept: the client loads, compares and saves them and reads them nowhere.
/// </summary>
[DataFixture]
public class RcG10SkillDamageFlagsTests
{
    [Test]
    [GameData]
    public void TheSkillOneDamageIsUnchanged()
    {
        using var packs = new PackSet(DataSets.Dir());
        var d = GameTables.Shared(packs, "en").SkillDamage.Get(1, 1, 0, 0);
        Assert.That(d, Is.Not.Null, "skill 1 level 1 motion 0 attack 0 (kms skilldata/000.xml, gms skill/00/00000001.xml)");
        Assert.That(d.Rate, Is.EqualTo(0.2f));
        Assert.That(d.HasDamage, Is.True);
    }

    [Test]
    [GameData("gms2")]
    public void TheGms2DamageFlagsAreRead()
    {
        using var packs = new PackSet(DataSets.Dir());
        var g = GameTables.Shared(packs, "en");
        var one = g.SkillDamage.Get(1, 1, 0, 0);
        Assert.That(one, Is.Not.Null, "gms/skill/00/00000001.xml skill 1");
        Assert.That((one.IgnoreOptimalHideDamageHitEffect, one.IgnoreOptimalHideDamageRemainEffect), Is.EqualTo((false, false)));
        var kept = g.SkillDamage.Get(70003124, 1, 0, 0);
        Assert.That(kept, Is.Not.Null, "gms/skill/70/70003124.xml");
        Assert.That((kept.IgnoreOptimalHideDamageHitEffect, kept.IgnoreOptimalHideDamageRemainEffect), Is.EqualTo((true, true)));
    }
}
